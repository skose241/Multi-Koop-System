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

public sealed class SessionTheftHandler(IServiceScopeFactory scopes, IPermissionCache cache, TimeProvider time) : ISessionTheftHandler
{
    public async Task RevokeFamilyAsTheft(Guid familyId, Guid userId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifier = new SecurityNotifier(db, time);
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
            if (user.Status == UserStatus.Active)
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
/// </summary>
public sealed class AuthJobProcessor(
    AppDbContext db, INationalIdProtector protector, ISmsSender sms, IOptions<AuthOptions> options, TimeProvider time, ILogger<AuthJobProcessor> logger)
    : IAuthJobProcessor
{
    private const int BatchSize = 20;

    public async Task<int> ProcessPending(CancellationToken ct)
    {
        var processed = 0;
        var jobs = await db.OtpRequestJobs.Where(j => j.ProcessedAt == null).OrderBy(j => j.CreatedAt).Take(BatchSize).ToListAsync(ct);
        foreach (var job in jobs)
        {
            try { await ProcessOtpJob(job, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "OTP isteği işlenemedi."); // istek değerleri loglanmaz
            }
            job.ProcessedAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            processed++;
        }

        var outbox = await db.SmsOutbox.Where(x => x.ProcessedAt == null).OrderBy(x => x.CreatedAt).Take(BatchSize).ToListAsync(ct);
        foreach (var item in outbox)
        {
            try { await ProcessOutbox(item, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Uyarı SMS'i gönderilemedi."); }
            item.ProcessedAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            processed++;
        }
        return processed;
    }

    private async Task ProcessOtpJob(OtpRequestJob job, CancellationToken ct)
    {
        var person = await db.Persons.FirstOrDefaultAsync(p => p.NationalIdHash == job.TcHash, ct);
        if (person is null || protector.Hash("phone:" + person.Phone) != job.PhoneHash) return; // eşleşme yok
        var user = await db.Users.FirstOrDefaultAsync(u => u.PersonId == person.Id, ct);
        if (user is null || user.Status == UserStatus.Inactive) return; // pasif hesap bu yolla açılamaz

        var o = options.Value.Otp;
        var now = time.GetUtcNow();
        var phoneHash = protector.Hash("phone:" + person.Phone);
        var since = now.AddHours(-24);
        var byPerson = await db.SmsLog.CountAsync(s => s.PersonId == person.Id && s.Kind == SmsKind.Otp && s.SentAt > since, ct);
        var byPhone = await db.SmsLog.CountAsync(s => s.PhoneHash == phoneHash && s.Kind == SmsKind.Otp && s.SentAt > since, ct);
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
            return;
        }
        db.SmsLog.Add(new SmsLogEntry { Id = Guid.CreateVersion7(), PersonId = person.Id, PhoneHash = phoneHash, Kind = SmsKind.Otp, SentAt = time.GetUtcNow() });
        await db.SaveChangesAsync(ct);
    }

    private async Task ProcessOutbox(SmsOutboxItem item, CancellationToken ct)
    {
        var person = await db.Persons.FirstOrDefaultAsync(p => p.Id == item.PersonId, ct);
        if (person is null) return;
        var now = time.GetUtcNow();
        var sentToday = await db.SmsLog.CountAsync(s => s.PersonId == person.Id && s.Kind == SmsKind.Alert && s.SentAt > now.AddHours(-24), ct);
        if (sentToday >= options.Value.Otp.MaxAlertSmsPerPersonPerDay) return; // kota dolu: sessizce gönderilmez
        await sms.SendAsync(new Common.Sms.SmsMessage(person.Phone, item.Text, SmsKind.Alert), ct);
        db.SmsLog.Add(new SmsLogEntry { Id = Guid.CreateVersion7(), PersonId = person.Id, PhoneHash = protector.Hash("phone:" + person.Phone), Kind = SmsKind.Alert, SentAt = time.GetUtcNow() });
    }

    public async Task Cleanup(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        db.OtpRequestJobs.RemoveRange(await db.OtpRequestJobs.Where(j => j.ProcessedAt != null && j.ProcessedAt < now.AddDays(-1)).ToListAsync(ct));
        db.SmsOutbox.RemoveRange(await db.SmsOutbox.Where(j => j.ProcessedAt != null && j.ProcessedAt < now.AddDays(-1)).ToListAsync(ct));
        db.LoginFailures.RemoveRange(await db.LoginFailures.Where(f => f.OccurredAt < now.AddDays(-2)).ToListAsync(ct));
        db.OtpCodes.RemoveRange(await db.OtpCodes.Where(c => c.CreatedAt < now.AddDays(-2)).ToListAsync(ct));
        db.SmsLog.RemoveRange(await db.SmsLog.Where(s => s.SentAt < now.AddDays(-7)).ToListAsync(ct));
        db.LoginLocks.RemoveRange(await db.LoginLocks.Where(l => l.LockedAt < now.AddDays(-30)).ToListAsync(ct));
        db.RefreshTokens.RemoveRange(await db.RefreshTokens.Where(t => t.FamilyExpiresAt < now.AddDays(-7)).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Arka plan çalışanı: kuyruğu yoklar (tek örnek; kuyruk satırları veritabanındadır, yeniden başlatmada kaybolmaz).</summary>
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
