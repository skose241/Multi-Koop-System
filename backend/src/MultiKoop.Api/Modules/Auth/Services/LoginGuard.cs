using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Services;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Auth.Policies;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.Api.Modules.Auth.Services;

/// <summary>
/// Kilit sayaçları. Akış (PIN girişi ve OTP doğrulama için aynı): <b>Reserve</b> (TC advisory kilidi altında kilit/sınır kontrolü + "bekleyen"
/// başarısız deneme satırı ekleme, hemen commit) -> asıl doğrulama (kilitsiz) -> başarıda <b>Release</b> (satırı sil), başarısızlıkta
/// <b>Confirm*</b> (satırı onayla, TC kilidi altında kilit/PIN geçersizleştirme/uyarı kararları). Yer ayırma doğrulamadan ÖNCE olduğu için eşzamanlı
/// isteklerin en çok sınır kadarı doğrulamaya ulaşır: "kilidi kontrol et -> PIN doğrula -> hatayı kaydet" yarışı yoktur.
/// Yazmalar AYRI bir kapsamda (kendi DbContext/transaction'ı): istek hatayla bitip audit transaction'ı geri alınsa da sayaç kalır.
/// Sayaç yerine olay satırı eklenir; sayım pencere sorgusuyla yapılır. Audit sayaç olarak kullanılmaz.
/// </summary>
public interface ILoginGuard
{
    /// <summary>Deneme için yer ayırır; kilit/sınır dolduysa null (çağıran kilit yanıtı verir). Dönen kimlik Release/Confirm'e verilir.</summary>
    Task<Guid?> Reserve(AttemptKind kind, string tcHash, string ipHash, CancellationToken ct);

    /// <summary>Başarılı deneme: yer ayırmayı siler (başarı hata sayısına girmez).</summary>
    Task Release(Guid reservationId, CancellationToken ct);

    /// <summary>Yanlış PIN (tanınmayan cihaz): denemeyi onaylar, kilit/PIN geçersizleştirme/uyarı kararlarını uygular.</summary>
    Task ConfirmLoginFailure(Guid reservationId, string tcHash, string ipHash, Guid? userId, CancellationToken ct);

    /// <summary>Yanlış/kullanılamaz OTP: denemeyi onaylar; TC+IP sınırı dolarsa OTP doğrulama kilidi; koda toplam yanlış deneme sayacı (<paramref name="otpId"/>).</summary>
    Task ConfirmOtpFailure(Guid reservationId, string tcHash, string ipHash, Guid? otpId, CancellationToken ct);

    /// <summary>Tanınan cihazdan yanlış PIN: kilit uygulanmaz; yalnızca cihaz güvenlik ağı sayacı.</summary>
    Task RecordRecognizedDeviceFailure(string tcHash, Guid deviceId, CancellationToken ct);
}

public sealed class LoginGuard(IServiceScopeFactory scopes, IOptions<AuthOptions> options, TimeProvider time, IPermissionCache cache) : ILoginGuard
{
    private LockOptions Lock => options.Value.Lock;

    private SecurityNotifier Notifier(AppDbContext db) => new(db, time, options.Value.Otp.MaxAlertSmsPerPersonPerDay);

    /// <summary>Bu TC (ve bu IP) için bu türe ait etkin kilidin bitişi; yoksa null.</summary>
    private static Task<DateTimeOffset?> ActiveLock(AppDbContext db, AttemptKind kind, string tcHash, string ipHash, DateTimeOffset now, CancellationToken ct) =>
        kind == AttemptKind.Login
            ? db.LoginLocks.AsNoTracking()
                .Where(l => l.TcHash == tcHash && l.LockedUntil > now && (l.Scope == LockScope.Tc || (l.Scope == LockScope.IpPair && l.IpHash == ipHash)))
                .MaxAsync(l => (DateTimeOffset?)l.LockedUntil, ct)
            : db.LoginLocks.AsNoTracking()
                .Where(l => l.TcHash == tcHash && l.LockedUntil > now && l.Scope == LockScope.OtpIpPair && l.IpHash == ipHash)
                .MaxAsync(l => (DateTimeOffset?)l.LockedUntil, ct);

    private static Task<bool> HasActiveLock(AppDbContext db, LockScope scope, string tcHash, string? ipHash, DateTimeOffset now, CancellationToken ct) =>
        db.LoginLocks.AnyAsync(l => l.TcHash == tcHash && l.Scope == scope && l.LockedUntil > now && (ipHash == null || l.IpHash == ipHash), ct);

    private Task<int> CountFailures(AppDbContext db, AttemptKind kind, string tcHash, string? ipHash, int windowMinutes, bool confirmedOnly, DateTimeOffset now, CancellationToken ct)
    {
        var since = now.AddMinutes(-windowMinutes);
        return db.LoginFailures.CountAsync(f => f.Kind == kind && f.TcHash == tcHash && (ipHash == null || f.IpHash == ipHash)
            && f.OccurredAt > since && (!confirmedOnly || !f.IsPending), ct);
    }

    public async Task<Guid?> Reserve(AttemptKind kind, string tcHash, string ipHash, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = time.GetUtcNow();
        var o = Lock;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AdvisoryLocks.Acquire(db, AuthCrypto.LockKey(tcHash), ct);

        if (await ActiveLock(db, kind, tcHash, ipHash, now, ct) is not null) return null;

        // Bekleyen (henüz sonucu bilinmeyen) denemeler de sayılır: sınır dolduysa bu istek doğrulamaya hiç ulaşmaz (kilit satırı henüz yazılmamış olsa da).
        if (kind == AttemptKind.Login)
        {
            if (LockPolicy.IpPairShouldLock(o, await CountFailures(db, kind, tcHash, ipHash, o.IpPairWindowMinutes, false, now, ct))
                || LockPolicy.TcWideShouldLock(o, await CountFailures(db, kind, tcHash, null, o.TcWideWindowMinutes, false, now, ct)))
                return null;
        }
        else if (LockPolicy.OtpIpShouldLock(o, await CountFailures(db, kind, tcHash, ipHash, o.OtpIpWindowMinutes, false, now, ct)))
            return null;

        var id = Guid.CreateVersion7();
        db.LoginFailures.Add(new LoginFailure { Id = id, Kind = kind, TcHash = tcHash, IpHash = ipHash, OccurredAt = now, IsPending = true });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task Release(Guid reservationId, CancellationToken ct)
    {
        // Doğrulama SONRASI kayıt: istemci bağlantıyı kessin diye iptal edilmez (bekleyen satır sızıp hata gibi sayılmasın); yalnızca iç zaman aşımı.
        using var inner = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        ct = inner.Token;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.LoginFailures.FirstOrDefaultAsync(f => f.Id == reservationId, ct);
        if (row is null) return;
        db.LoginFailures.Remove(row);
        await db.SaveChangesAsync(ct);
    }

    public async Task ConfirmLoginFailure(Guid reservationId, string tcHash, string ipHash, Guid? userId, CancellationToken ct)
    {
        // Doğrulama SONRASI kayıt: istemci bağlantıyı kessin diye iptal edilmez (bekleyen satır sızıp hata gibi sayılmasın); yalnızca iç zaman aşımı.
        using var inner = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        ct = inner.Token;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifier = Notifier(db);
        var now = time.GetUtcNow();
        var o = Lock;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AdvisoryLocks.Acquire(db, AuthCrypto.LockKey(tcHash), ct);

        var row = await db.LoginFailures.FirstOrDefaultAsync(f => f.Id == reservationId, ct);
        if (row is not null) { row.IsPending = false; await db.SaveChangesAsync(ct); }

        var ipCount = await CountFailures(db, AttemptKind.Login, tcHash, ipHash, o.IpPairWindowMinutes, true, now, ct);
        var tcCount = await CountFailures(db, AttemptKind.Login, tcHash, null, o.TcWideWindowMinutes, true, now, ct);

        // Kilit zaten etkinse (aynı eşiği geçen başka bir onay önce yazdı) ikinci satır eklenmez.
        DateTimeOffset? lockedUntil = null;
        var wideLockApplied = false;
        if (LockPolicy.IpPairShouldLock(o, ipCount) && !await HasActiveLock(db, LockScope.IpPair, tcHash, ipHash, now, ct))
        {
            lockedUntil = now.AddMinutes(o.IpPairLockMinutes);
            db.LoginLocks.Add(new LoginLock { Id = Guid.CreateVersion7(), Scope = LockScope.IpPair, TcHash = tcHash, IpHash = ipHash, LockedAt = now, LockedUntil = lockedUntil.Value });
        }
        if (LockPolicy.TcWideShouldLock(o, tcCount) && !await HasActiveLock(db, LockScope.Tc, tcHash, null, now, ct))
        {
            var wideUntil = now.AddMinutes(o.TcWideLockMinutes);
            lockedUntil = lockedUntil is null || wideUntil > lockedUntil ? wideUntil : lockedUntil;
            db.LoginLocks.Add(new LoginLock { Id = Guid.CreateVersion7(), Scope = LockScope.Tc, TcHash = tcHash, LockedAt = now, LockedUntil = wideUntil });
            wideLockApplied = true;
        }
        if (lockedUntil is not null)
            notifier.AuditEvent(SecurityEvents.LockApplied, userId, wideLockApplied ? "TC geniş sınırı doldu; TC kilitlendi." : "TC+IP sınırı doldu; IP kilitlendi.");
        await db.SaveChangesAsync(ct);

        var invalidated = false;
        Guid? changedUser = null;
        if (userId is { } uid)
        {
            var user = await db.Users.Include(u => u.Person).FirstAsync(u => u.Id == uid, ct);
            if (wideLockApplied && user.PinHash is not null)
            {
                // Art arda dolum: zaman penceresiyle sayılır ("son başarılı girişten beri" değil). Hesap sahibi tanınan cihazından yakın zamanda
                // başarılı giriş/yenileme yaptıysa PIN geçersizleştirilmez (TC kilidi yine uygulanmıştır; tanınan cihaz kilitten muaftır).
                var windowStart = now.AddHours(-o.WideLockCountWindowHours);
                var wideLocks = await db.LoginLocks.CountAsync(l => l.TcHash == tcHash && l.Scope == LockScope.Tc && l.LockedAt > windowStart, ct);
                var activeSince = now.AddDays(-o.OwnerActiveDays);
                var ownerActive = await db.TrustedDevices.AnyAsync(d => d.UserId == uid && d.RevokedAt == null && d.LastSeenAt > activeSince, ct);
                if (LockPolicy.ShouldInvalidatePin(o, wideLocks, ownerActive))
                {
                    user.PinHash = null;
                    invalidated = true;
                    changedUser = user.Id;
                    notifier.AuditEvent(SecurityEvents.PinInvalidated, user.Id, "Geniş kilit sınırı kısa sürede art arda doldu ve hesap sahibi yakın zamanda tanınan cihazından girmedi; PIN geçersiz kılındı (yalnızca OTP ile yeni PIN).");
                    await notifier.Notify(user.Id, user.PersonId, NotificationTypes.PinInvalidated, "PIN geçersiz kılındı", SecurityNotifier.PinInvalidatedBody, ct);
                }
            }

            // Uyarı: yalnızca etkin hesap sahibine, seyreltilmiş (varsayılan saatte en fazla bir).
            if (user.Status == UserStatus.Active
                && LockPolicy.ShouldAlert(o, now, await notifier.LastAlertAt(user.Id, user.PersonId, NotificationTypes.UnrecognizedDeviceAttempt, ct)))
                await notifier.Notify(user.Id, user.PersonId, NotificationTypes.UnrecognizedDeviceAttempt, "Güvenlik uyarısı", SecurityNotifier.UnrecognizedDeviceBody, ct);
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        if (invalidated && changedUser is { } id) cache.InvalidateUser(id);
    }

    public async Task ConfirmOtpFailure(Guid reservationId, string tcHash, string ipHash, Guid? otpId, CancellationToken ct)
    {
        // Doğrulama SONRASI kayıt: istemci bağlantıyı kessin diye iptal edilmez (bekleyen satır sızıp hata gibi sayılmasın); yalnızca iç zaman aşımı.
        using var inner = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        ct = inner.Token;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = time.GetUtcNow();
        var o = Lock;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AdvisoryLocks.Acquire(db, AuthCrypto.LockKey(tcHash), ct);

        var row = await db.LoginFailures.FirstOrDefaultAsync(f => f.Id == reservationId, ct);
        if (row is not null) { row.IsPending = false; await db.SaveChangesAsync(ct); }

        // Kodun toplam yanlış deneme sayacı: geniş üst sınır (dağıtık kaba kuvvet); TC+IP sayacı asıl sınırdır.
        if (otpId is { } oid)
        {
            var otp = await db.OtpCodes.FirstOrDefaultAsync(c => c.Id == oid && c.ConsumedAt == null && c.InvalidatedAt == null, ct);
            if (otp is not null)
            {
                otp.FailedAttempts++;
                if (otp.FailedAttempts >= options.Value.Otp.MaxWrongAttemptsPerCode) otp.InvalidatedAt = now;
            }
        }

        var ipCount = await CountFailures(db, AttemptKind.Otp, tcHash, ipHash, o.OtpIpWindowMinutes, true, now, ct);
        if (LockPolicy.OtpIpShouldLock(o, ipCount) && !await HasActiveLock(db, LockScope.OtpIpPair, tcHash, ipHash, now, ct))
        {
            db.LoginLocks.Add(new LoginLock
            {
                Id = Guid.CreateVersion7(), Scope = LockScope.OtpIpPair, TcHash = tcHash, IpHash = ipHash, LockedAt = now, LockedUntil = now.AddMinutes(o.OtpIpLockMinutes),
            });
            Notifier(db).AuditEvent(SecurityEvents.LockApplied, null, "OTP doğrulama TC+IP sınırı doldu; bu IP için OTP doğrulama kilitlendi.");
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task RecordRecognizedDeviceFailure(string tcHash, Guid deviceId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifier = Notifier(db);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AdvisoryLocks.Acquire(db, AuthCrypto.LockKey(tcHash), ct);
        var device = await db.TrustedDevices.FirstOrDefaultAsync(d => d.Id == deviceId && d.RevokedAt == null, ct);
        if (device is null) { await tx.CommitAsync(ct); return; }
        device.FailedAttempts++;
        if (LockPolicy.DeviceShouldBeDemoted(Lock, device.FailedAttempts))
        {
            device.RevokedAt = time.GetUtcNow();
            device.RevokeReason = "too_many_failures";
            notifier.AuditEvent(SecurityEvents.DeviceDemoted, device.UserId, "Tanınan cihaz art arda yanlış PIN nedeniyle tanınmazlığa düşürüldü.");
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
