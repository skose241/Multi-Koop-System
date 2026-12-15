using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Common.Sms;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Services;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Auth.Policies;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.Api.Modules.Auth.Services;

/// <summary>Çalınma şüphesi: zincirin tamamını iptal eder (ayrı kapsamda kalıcı; çağıran istek 401 ile bitip geri alınsa da kalır).</summary>
public interface ISessionTheftHandler
{
    Task RevokeFamilyAsTheft(Guid familyId, Guid userId, CancellationToken ct);
}

public sealed class SessionTheftHandler(IServiceScopeFactory scopes, IPermissionCache cache, IOptions<AuthOptions> options, TimeProvider time) : ISessionTheftHandler
{
    public async Task RevokeFamilyAsTheft(Guid familyId, Guid userId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifier = new SecurityNotifier(db, time, options.Value.Otp.MaxAlertSmsPerPersonPerDay);
        var now = time.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var tokens = await db.RefreshTokens.Where(t => t.FamilyId == familyId).ToListAsync(ct);
        foreach (var t in tokens.Where(t => t.RevokedAt is null)) { t.RevokedAt = now; t.RevokeReason = "theft"; }
        var deviceIds = tokens.Select(t => t.DeviceId).Distinct().ToList();
        foreach (var d in await db.TrustedDevices.Where(d => deviceIds.Contains(d.Id) && d.RevokedAt == null).ToListAsync(ct))
        { d.RevokedAt = now; d.RevokeReason = "theft"; }

        // Çalınmış olabilecek erişim belirteci de hemen geçersiz olsun.
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is not null)
        {
            user.TokenVersion++;
            notifier.AuditEvent(SecurityEvents.TokenTheftDetected, userId, "Kullanılmış yenileme belirteci tekrar kullanıldı; oturum zinciri iptal edildi.");
            // Bildirim kullanıcı başına seyreltilir (varsayılan saatte en fazla bir); zincir iptali ve audit her seferinde yapılır.
            if (user.Status == UserStatus.Active
                && LockPolicy.ShouldAlert(options.Value.Lock, now, await notifier.LastAlertAt(user.Id, user.PersonId, NotificationTypes.SessionTheftSuspected, ct)))
                await notifier.Notify(user.Id, user.PersonId, NotificationTypes.SessionTheftSuspected, "Güvenlik uyarısı", SecurityNotifier.TheftBody, ct);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        cache.InvalidateUser(userId);
    }
}

public interface IAuthJobProcessor
{
    /// <summary>Bekleyen OTP isteklerini ve uyarı SMS'lerini işler; işlenen iş sayısını döner.</summary>
    Task<int> ProcessPending(CancellationToken ct);
    Task Cleanup(CancellationToken ct);
}

/// <summary>
/// OTP kuyruğu ve SMS gönderimi (arka plan). Eşleşme yok/hesap pasif/kota dolu/bekleme süresi dolmadı: SESSİZCE atlanır (istek yanıtı
/// bundan etkilenmez). Kota yalnızca GERÇEKTEN gönderilen SMS'leri sayar (<c>sms_log</c>): gönderim başarısızsa sayılmaz.
/// <para>
/// İş alma: <c>FOR UPDATE SKIP LOCKED</c> (<see cref="QueueClaims"/>) — birden çok örnek aynı işi iki kez almaz. Her iş KENDİ DI kapsamında
/// (taze DbContext/ChangeTracker) ve kendi transaction'ında işlenir; bir işin hatası diğerlerini bozmaz. Hata olursa transaction geri alınır,
/// ayrı bir kapsamda deneme sayacı artırılır ve yeniden deneme bekletilir; <see cref="WorkerOptions.MaxAttempts"/> dolunca iş "başarısız"
/// işaretlenir ve kuyruk onu bir daha almaz (zehirli iş kuyruğu kilitlemez).
/// </para>
/// </summary>
public sealed class AuthJobProcessor(
    IServiceScopeFactory scopes, IOptions<AuthOptions> options, TimeProvider time, ILogger<AuthJobProcessor> logger)
    : IAuthJobProcessor
{
    private const int BatchSize = 20;
    private const int CleanupChunk = 500;

    public async Task<int> ProcessPending(CancellationToken ct)
    {
        var processed = 0;
        for (var i = 0; i < BatchSize && await ProcessNext<OtpRequestJob>(ct); i++) processed++;
        for (var i = 0; i < BatchSize && await ProcessNext<SmsOutboxItem>(ct); i++) processed++;
        return processed;
    }

    /// <summary>Sıradaki bir işi (kendi kapsamında) işler; iş yoksa false.</summary>
    private async Task<bool> ProcessNext<TJob>(CancellationToken ct) where TJob : class
    {
        Guid? claimedId = null;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            var db = sp.GetRequiredService<AppDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var now = time.GetUtcNow();

            if (typeof(TJob) == typeof(OtpRequestJob))
            {
                var job = await QueueClaims.ClaimOtpJob(db, now, ct);
                if (job is null) return false;
                claimedId = job.Id;
                await ProcessOtpJob(db, sp, job, ct);
                job.ProcessedAt = time.GetUtcNow();
            }
            else
            {
                var item = await QueueClaims.ClaimSmsOutbox(db, now, ct);
                if (item is null) return false;
                claimedId = item.Id;
                await ProcessOutbox(db, sp, item, ct);
                item.ProcessedAt = time.GetUtcNow();
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Arka plan işi işlenemedi ({Kind}).", typeof(TJob).Name); // istek değerleri loglanmaz
            // Hatalı iş geri alındı; ayrı kapsamda deneme sayacı artırılır. İş alınamadıysa (ör. veritabanı hazır değil) kuyruk durumu değişmez.
            if (claimedId is { } id) await RecordFailure<TJob>(id, ct);
            return claimedId is not null; // hatalı iş sayıldı; döngü sıradaki işe geçer (bekleme süresi sayesinde aynı işi hemen tekrar almaz)
        }
    }

    private async Task RecordFailure<TJob>(Guid id, CancellationToken ct) where TJob : class
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var w = options.Value.Worker;
            var now = time.GetUtcNow();
            if (typeof(TJob) == typeof(OtpRequestJob))
            {
                var job = await db.OtpRequestJobs.FirstOrDefaultAsync(j => j.Id == id, ct);
                if (job is null) return;
                job.Attempts++;
                if (job.Attempts >= w.MaxAttempts) job.FailedAt = now; else job.NextAttemptAt = now.AddSeconds(w.RetryBackoffSeconds * job.Attempts);
            }
            else
            {
                var item = await db.SmsOutbox.FirstOrDefaultAsync(j => j.Id == id, ct);
                if (item is null) return;
                item.Attempts++;
                if (item.Attempts >= w.MaxAttempts)
                {
                    item.FailedAt = now;
                    if (HouseholdNotifier.IsNoticeType(item.Type)) await FallbackToInApp(db, item, ct); // kalıcı başarısız: uygulama içine düş
                }
                else item.NextAttemptAt = now.AddSeconds(w.RetryBackoffSeconds * item.Attempts);
            }
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Arka plan işinin hata sayacı yazılamadı ({Kind}).", typeof(TJob).Name);
        }
    }

    private async Task ProcessOtpJob(AppDbContext db, IServiceProvider sp, OtpRequestJob job, CancellationToken ct)
    {
        var protector = sp.GetRequiredService<INationalIdProtector>();
        var sms = sp.GetRequiredService<ISmsSender>();
        var person = await db.Persons.FirstOrDefaultAsync(p => p.NationalIdHash == job.TcHash, ct);
        if (person is null || protector.Hash("phone:" + person.Phone) != job.PhoneHash) return; // eşleşme yok
        var user = await db.Users.FirstOrDefaultAsync(u => u.PersonId == person.Id, ct);
        if (user is null || user.Status == UserStatus.Inactive) return; // pasif hesap bu yolla açılamaz

        var o = options.Value.Otp;
        var now = time.GetUtcNow();
        var phoneHash = protector.Hash("phone:" + person.Phone);
        var since = now.AddHours(-24);
        // Personelin kota sıfırlaması: kota yalnızca sıfırlamadan SONRA gönderilen OTP SMS'lerini sayar (sms_log silinmez).
        var personReset = await db.OtpQuotaResets.Where(r => r.PersonId == person.Id).MaxAsync(r => (DateTimeOffset?)r.ResetAt, ct);
        var phoneReset = await db.OtpQuotaResets.Where(r => r.PhoneHash == phoneHash).MaxAsync(r => (DateTimeOffset?)r.ResetAt, ct);
        var personSince = personReset is { } pr && pr > since ? pr : since;
        var phoneSince = phoneReset is { } hr && hr > since ? hr : since;
        var byPerson = await db.SmsLog.CountAsync(s => s.PersonId == person.Id && s.Kind == SmsKind.Otp && s.SentAt > personSince, ct);
        var byPhone = await db.SmsLog.CountAsync(s => s.PhoneHash == phoneHash && s.Kind == SmsKind.Otp && s.SentAt > phoneSince, ct);
        var last = await db.SmsLog.Where(s => s.PersonId == person.Id && s.Kind == SmsKind.Otp).MaxAsync(s => (DateTimeOffset?)s.SentAt, ct);
        if (byPerson >= o.MaxPerPersonPerDay || byPhone >= o.MaxPerPhonePerDay) return; // kota dolu: sessizce gönderilmez
        if (last is { } l && now - l < TimeSpan.FromSeconds(o.ResendCooldownSeconds)) return;

        // Yeni kod eskisini iptal eder.
        foreach (var old in await db.OtpCodes.Where(x => x.UserId == user.Id && x.ConsumedAt == null && x.InvalidatedAt == null).ToListAsync(ct))
            old.InvalidatedAt = now;
        await db.SaveChangesAsync(ct); // kısmi tekillik indeksi: önce eski iptal yazılsın

        var code = OtpPolicy.Generate();
        var otp = new OtpCode { Id = Guid.CreateVersion7(), UserId = user.Id, CreatedAt = now, ExpiresAt = now.AddMinutes(o.ValidMinutes) };
        otp.CodeHash = protector.Hash($"otp:{otp.Id}:{code}");
        db.OtpCodes.Add(otp);
        await db.SaveChangesAsync(ct);

        try
        {
            await sms.SendAsync(new Common.Sms.SmsMessage(person.Phone,
                $"Multi-Koop doğrulama kodunuz: {code}. {o.ValidMinutes} dakika geçerlidir; kimseyle paylaşmayın.", SmsKind.Otp), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            otp.InvalidatedAt = time.GetUtcNow(); // gönderilemeyen kod kullanılamaz; kota sayılmaz
            await db.SaveChangesAsync(ct);
            logger.LogError(ex, "OTP SMS'i gönderilemedi."); // kod/telefon loglanmaz
            return; // OTP isteği tekrar denenmez: kullanıcı yeni kod ister (eski kodu yeniden göndermek güvenli değil)
        }
        db.SmsLog.Add(new SmsLogEntry { Id = Guid.CreateVersion7(), PersonId = person.Id, PhoneHash = phoneHash, Kind = SmsKind.Otp, SentAt = time.GetUtcNow() });
    }

    /// <summary>Uyarı SMS'i: gönderim hatası İSTİSNA olarak yukarı çıkar (iş geri alınır, sınırlı yeniden denenir).</summary>
    /// <summary>SMS ile gidemeyen iş bildirimini uygulama içine (push dahil) yazar; SaveChanges çağırmaz.</summary>
    private async Task FallbackToInApp(AppDbContext db, SmsOutboxItem item, CancellationToken ct)
    {
        if (item.FallbackTitle is null || item.FallbackBody is null) return;
        var userId = await db.Users.AsNoTracking().Where(u => u.PersonId == item.PersonId && u.Status != UserStatus.Inactive).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
        if (userId is null) return;
        db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), UserId = userId.Value, Type = item.Type, Title = item.FallbackTitle, Body = item.FallbackBody, CreatedAt = time.GetUtcNow() });
    }

    private async Task ProcessOutbox(AppDbContext db, IServiceProvider sp, SmsOutboxItem item, CancellationToken ct)
    {
        var protector = sp.GetRequiredService<INationalIdProtector>();
        var sms = sp.GetRequiredService<ISmsSender>();
        var person = await db.Persons.FirstOrDefaultAsync(p => p.Id == item.PersonId, ct);
        if (person is null) return;
        var now = time.GetUtcNow();
        // İş bildirimleri (avans sonucu vb.): kişi başına günlük GERÇEKTEN gönderilen sınırı; dolunca sessizce gönderilmez (kuyruğa alırken zaten uygulama içine düşer).
        var notice = HouseholdNotifier.IsNoticeType(item.Type);
        if (notice)
        {
            var sentNotices = await db.SmsLog.CountAsync(s => s.PersonId == person.Id && s.Kind == SmsKind.Notice && s.SentAt > now.AddHours(-24), ct);
            if (sentNotices >= options.Value.Otp.MaxNoticeSmsPerPersonPerDay) { await FallbackToInApp(db, item, ct); return; } // gönderim anında kota doldu: bildirim kaybolmaz
        }
        // Günlük kota yalnızca kritik olmayan uyarılar içindir; kritik uyarılar (PIN geçersiz, çalınma) her zaman gider.
        else if (!SecurityNotifier.IsCritical(item.Type))
        {
            var sentToday = await db.SmsOutbox.CountAsync(x => x.PersonId == person.Id && x.Type == item.Type && x.Id != item.Id && x.ProcessedAt != null && x.CreatedAt > now.AddHours(-24), ct);
            if (sentToday >= options.Value.Otp.MaxAlertSmsPerPersonPerDay) return; // kota dolu (kuyruğa alırken de uygulanır)
        }
        var kind = notice ? SmsKind.Notice : SmsKind.Alert;
        await sms.SendAsync(new Common.Sms.SmsMessage(person.Phone, item.Text, kind), ct);
        db.SmsLog.Add(new SmsLogEntry { Id = Guid.CreateVersion7(), PersonId = person.Id, PhoneHash = protector.Hash("phone:" + person.Phone), Kind = kind, SentAt = time.GetUtcNow() });
    }

    public async Task Cleanup(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var ret = options.Value.Retention;
        var recognitionDays = options.Value.Refresh.DeviceRecognitionDays;

        // audit_logs'a DOKUNULMAZ (değiştirilemez). Parçalar hâlinde silinir (büyük tablolarda bellek/kilit şişmesin).
        await Purge(db => db.OtpRequestJobs.Where(j => (j.ProcessedAt != null && j.ProcessedAt < now.AddDays(-1)) || (j.FailedAt != null && j.FailedAt < now.AddDays(-7))), ct);
        await Purge(db => db.SmsOutbox.Where(j => (j.ProcessedAt != null && j.ProcessedAt < now.AddDays(-1)) || (j.FailedAt != null && j.FailedAt < now.AddDays(-7))), ct);
        await Purge(db => db.LoginFailures.Where(f => f.OccurredAt < now.AddDays(-2)), ct);
        await Purge(db => db.OtpCodes.Where(c => c.CreatedAt < now.AddDays(-2)), ct);
        await Purge(db => db.OtpQuotaResets.Where(r => r.ResetAt < now.AddDays(-2)), ct);
        await Purge(db => db.SmsLog.Where(s => s.SentAt < now.AddDays(-7)), ct);
        await Purge(db => db.LoginLocks.Where(l => l.LockedUntil < now.AddDays(-ret.LockDays)), ct);
        await Purge(db => db.RefreshTokens.Where(t => t.FamilyExpiresAt < now.AddDays(-7) || (t.RevokedAt != null && t.RevokedAt < now.AddDays(-30))), ct);
        // İptal edilmiş ya da tanıma süresini (+ ek gün) aşmış, artık hiçbir işe yaramayan cihaz kayıtları (bağlı eski belirteçler de gider).
        await Purge(db => db.TrustedDevices.Where(d =>
            (d.RevokedAt != null && d.RevokedAt < now.AddDays(-ret.TrustedDeviceDays))
            || (d.RevokedAt == null && d.LastSeenAt < now.AddDays(-(recognitionDays + ret.TrustedDeviceDays)))), ct);
        await Purge(db => db.Notifications.Where(n => (n.ReadAt != null && n.CreatedAt < now.AddDays(-ret.ReadNotificationDays)) || n.CreatedAt < now.AddDays(-ret.AnyNotificationDays)), ct);
    }

    private async Task Purge<TEntity>(Func<AppDbContext, IQueryable<TEntity>> query, CancellationToken ct) where TEntity : class
    {
        while (true)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await query(db).Take(CleanupChunk).ToListAsync(ct);
            if (rows.Count == 0) return;
            db.RemoveRange(rows);
            await db.SaveChangesAsync(ct);
            if (rows.Count < CleanupChunk) return;
        }
    }
}

/// <summary>Arka plan çalışanı: kuyruğu yoklar (veritabanı kuyruğu, SKIP LOCKED: birden çok örnek güvenle çalışabilir).</summary>
public sealed class AuthBackgroundWorker(IServiceScopeFactory scopes, IOptions<AuthOptions> options, ILogger<AuthBackgroundWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Worker.Enabled || StartupGuards.IsDocumentGeneration) return;
        var lastCleanup = DateTimeOffset.MinValue;
        var delay = TimeSpan.FromSeconds(Math.Max(1, options.Value.Worker.PollSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<IAuthJobProcessor>();
                await processor.ProcessPending(stoppingToken);
                if (DateTimeOffset.UtcNow - lastCleanup > TimeSpan.FromHours(1))
                {
                    await processor.Cleanup(stoppingToken);
                    lastCleanup = DateTimeOffset.UtcNow;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Kimlik arka plan işi hatası."); // açılışta veritabanı hazır değilse sonraki turda tekrar denenir
            }
            try { await Task.Delay(delay, stoppingToken); } catch (OperationCanceledException) { }
        }
    }
}
