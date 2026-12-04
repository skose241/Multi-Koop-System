using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Services;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Auth.Policies;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.Api.Modules.Auth.Services;

/// <param name="AlreadyLocked">Kayıt anında kilit zaten etkindi (eşzamanlı istek): deneme sayılmadı, yanıt kilit yanıtıdır.</param>
public sealed record FailureResult(bool AlreadyLocked, DateTimeOffset? LockedUntil);

/// <summary>
/// Kilit sayaçları. Yazmalar AYRI bir kapsamda (kendi DbContext/transaction'ı) ve TC başına advisory kilit altında yapılır:
/// (1) istek hatayla bitip audit transaction'ı geri alınsa da sayaç kalır; (2) eşzamanlı yanlış denemeler serileşir, sayaç kaybolmaz
/// ve kilit satırı çiftlenmez. Sayaç yerine olay satırı eklenir; sayım pencere sorgusuyla yapılır. Audit sayaç olarak kullanılmaz.
/// </summary>
public interface ILoginGuard
{
    /// <summary>Bu TC (ve bu IP) için etkin kilidin bitişi; kilit yoksa null.</summary>
    Task<DateTimeOffset?> ActiveLockUntil(string tcHash, string ipHash, CancellationToken ct);

    /// <summary>Tanınmayan cihazdan yanlış PIN. Kilit zaten etkinse (eşzamanlı istek) kayıt eklenmez, Locked döner.</summary>
    Task<FailureResult> RecordUnrecognizedFailure(string tcHash, string ipHash, Guid? userId, CancellationToken ct);

    /// <summary>Tanınan cihazdan yanlış PIN: kilit uygulanmaz; yalnızca cihaz güvenlik ağı sayacı.</summary>
    Task RecordRecognizedDeviceFailure(string tcHash, Guid deviceId, CancellationToken ct);
}

public sealed class LoginGuard(IServiceScopeFactory scopes, IOptions<AuthOptions> options, TimeProvider time, IPermissionCache cache) : ILoginGuard
{
    private LockOptions Lock => options.Value.Lock;

    public async Task<DateTimeOffset?> ActiveLockUntil(string tcHash, string ipHash, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await ActiveLock(db, tcHash, ipHash, time.GetUtcNow(), ct);
    }

    private static Task<DateTimeOffset?> ActiveLock(AppDbContext db, string tcHash, string ipHash, DateTimeOffset now, CancellationToken ct) =>
        db.LoginLocks.AsNoTracking()
            .Where(l => l.TcHash == tcHash && l.LockedUntil > now && (l.Scope == LockScope.Tc || l.IpHash == ipHash))
            .MaxAsync(l => (DateTimeOffset?)l.LockedUntil, ct);

    public async Task<FailureResult> RecordUnrecognizedFailure(string tcHash, string ipHash, Guid? userId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        var notifier = new SecurityNotifier(db, time);
        var now = time.GetUtcNow();
        var o = Lock;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AdvisoryLocks.Acquire(db, AuthCrypto.LockKey(tcHash), ct);

        if (await ActiveLock(db, tcHash, ipHash, now, ct) is { } until) return new FailureResult(true, until);

        db.LoginFailures.Add(new LoginFailure { Id = Guid.CreateVersion7(), TcHash = tcHash, IpHash = ipHash, OccurredAt = now });
        await db.SaveChangesAsync(ct);

        var ipCount = await db.LoginFailures.CountAsync(f => f.TcHash == tcHash && f.IpHash == ipHash && f.OccurredAt > now.AddMinutes(-o.IpPairWindowMinutes), ct);
        var tcCount = await db.LoginFailures.CountAsync(f => f.TcHash == tcHash && f.OccurredAt > now.AddMinutes(-o.TcWideWindowMinutes), ct);

        DateTimeOffset? lockedUntil = null;
        var wideLockApplied = false;
        if (LockPolicy.IpPairShouldLock(o, ipCount))
        {
            lockedUntil = now.AddMinutes(o.IpPairLockMinutes);
            db.LoginLocks.Add(new LoginLock { Id = Guid.CreateVersion7(), Scope = LockScope.IpPair, TcHash = tcHash, IpHash = ipHash, LockedAt = now, LockedUntil = lockedUntil.Value });
        }
        if (LockPolicy.TcWideShouldLock(o, tcCount))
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
                var wideQuery = db.LoginLocks.Where(l => l.TcHash == tcHash && l.Scope == LockScope.Tc);
                if (user.LastLoginAt is { } lastLogin) wideQuery = wideQuery.Where(l => l.LockedAt > lastLogin);
                var wideLocks = await wideQuery.CountAsync(ct);
                if (LockPolicy.ShouldInvalidatePin(o, wideLocks))
                {
                    user.PinHash = null;
                    invalidated = true;
                    changedUser = user.Id;
                    notifier.AuditEvent(SecurityEvents.PinInvalidated, user.Id, "Art arda geniş kilit sınırı doldu; PIN geçersiz kılındı (yalnızca OTP ile yeni PIN).");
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
        return new FailureResult(false, lockedUntil);
    }

    public async Task RecordRecognizedDeviceFailure(string tcHash, Guid deviceId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifier = new SecurityNotifier(db, time);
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

/// <summary>OTP yanlış deneme sayacı (ayrı kapsam + TC kilidi; atomik). Deneme hakkı dolunca kod iptal olur.</summary>
public interface IOtpAttemptRecorder
{
    Task RecordWrong(string tcHash, Guid otpId, CancellationToken ct);
}

public sealed class OtpAttemptRecorder(IServiceScopeFactory scopes, IOptions<AuthOptions> options, TimeProvider time) : IOtpAttemptRecorder
{
    public async Task RecordWrong(string tcHash, Guid otpId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AdvisoryLocks.Acquire(db, AuthCrypto.LockKey(tcHash), ct);
        var otp = await db.OtpCodes.FirstOrDefaultAsync(o => o.Id == otpId && o.ConsumedAt == null && o.InvalidatedAt == null, ct);
        if (otp is not null)
        {
            otp.FailedAttempts++;
            if (otp.FailedAttempts >= options.Value.Otp.MaxWrongAttempts) otp.InvalidatedAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }
}
