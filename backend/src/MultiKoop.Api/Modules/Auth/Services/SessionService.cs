using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Auth.Policies;

namespace MultiKoop.Api.Modules.Auth.Services;

/// <summary>Belirteç çifti + cihaz belirteci. Çerez modunda refresh/cihaz değerleri gövdeden çıkarılıp çereze yazılır.</summary>
public sealed record AuthTokensDto(
    string AccessToken, DateTimeOffset AccessTokenExpiresAt,
    string? RefreshToken, DateTimeOffset RefreshTokenExpiresAt,
    string? DeviceToken);

/// <summary>Oturum yönetimi (ana DbContext üzerinde: çağıran işlem transaction'ına katılır; SaveChanges çağıran yapar).</summary>
public sealed class SessionService(AppDbContext db, IJwtTokenService jwt, IOptions<AuthOptions> options, TimeProvider time)
{
    private RefreshOptions Refresh => options.Value.Refresh;

    public Task<TrustedDevice?> FindRecognizedDevice(string? deviceToken, Guid? userId, CancellationToken ct) =>
        FindDevice(deviceToken, userId, ct, requireRecognized: true);

    private async Task<TrustedDevice?> FindDevice(string? deviceToken, Guid? userId, CancellationToken ct, bool requireRecognized)
    {
        if (string.IsNullOrWhiteSpace(deviceToken) || deviceToken.Length > 100) return null;
        var hash = AuthCrypto.Sha256(deviceToken);
        var d = await db.TrustedDevices.FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (d is null) return null;
        if (!requireRecognized) return d;
        return DeviceRecognition.IsRecognized(d.UserId, userId, d.RevokedAt, d.LastSeenAt, time.GetUtcNow(),
            TimeSpan.FromDays(Refresh.DeviceRecognitionDays)) ? d : null;
    }

    /// <summary>Yeni oturum: (yoksa) yeni cihaz + yeni refresh zinciri. Cihaz belirteci yalnızca yeni cihazda döner.</summary>
    public AuthTokensDto StartSession(User user, TrustedDevice? recognized)
    {
        var now = time.GetUtcNow();
        string? deviceToken = null;
        var device = recognized;
        if (device is null)
        {
            deviceToken = AuthCrypto.NewToken();
            device = new TrustedDevice { Id = Guid.CreateVersion7(), UserId = user.Id, TokenHash = AuthCrypto.Sha256(deviceToken), CreatedAt = now, LastSeenAt = now };
            db.TrustedDevices.Add(device);
        }
        else { device.LastSeenAt = now; device.FailedAttempts = 0; }

        var familyExpires = now.AddDays(Refresh.AbsoluteDays);
        return NewRefresh(user, device.Id, Guid.CreateVersion7(), familyExpires, now, deviceToken);
    }

    /// <summary>Rotasyon: aynı zincirde yeni token (mutlak ömür sabit, kayan ömür yenilenir).</summary>
    public AuthTokensDto Rotate(User user, RefreshToken used, TrustedDevice device)
    {
        var now = time.GetUtcNow();
        used.UsedAt = now;
        device.LastSeenAt = now;
        return NewRefresh(user, used.DeviceId, used.FamilyId, used.FamilyExpiresAt, now, null, used.Id);
    }

    /// <summary>
    /// Yeniden gelen ve kabul edilen kullanılmış belirteç için aynı zincirde EŞDEĞER yeni (kardeş) belirteç verir; kullanılmış belirteç
    /// olduğu gibi kalır. (İlk yanıtın belirteci yalnızca özetle saklandığından aynı belirteç yeniden verilemez.)
    /// </summary>
    public AuthTokensDto IssueReplay(User user, RefreshToken used, TrustedDevice device)
    {
        var now = time.GetUtcNow();
        device.LastSeenAt = now;
        return NewRefresh(user, used.DeviceId, used.FamilyId, used.FamilyExpiresAt, now, null, used.Id);
    }

    private AuthTokensDto NewRefresh(User user, Guid deviceId, Guid familyId, DateTimeOffset familyExpires, DateTimeOffset now, string? deviceToken, Guid? previousTokenId = null)
    {
        var raw = AuthCrypto.NewToken();
        var sliding = now.AddDays(Refresh.SlidingDays);
        var expires = sliding < familyExpires ? sliding : familyExpires;
        db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.CreateVersion7(), UserId = user.Id, FamilyId = familyId, DeviceId = deviceId, TokenHash = AuthCrypto.Sha256(raw),
            CreatedAt = now, ExpiresAt = expires, FamilyExpiresAt = familyExpires, PreviousTokenId = previousTokenId,
        });
        var access = jwt.CreateAccessToken(user.Id, user.TokenVersion, out var accessExpires);
        return new AuthTokensDto(access, accessExpires, raw, expires, deviceToken);
    }

    /// <summary>
    /// Kullanıcının tüm refresh token'larını ve cihaz tanımalarını iptal eder, erişim belirteçlerini geçersiz kılar (TokenVersion++).
    /// <paramref name="clearPin"/>: PIN de geçersiz olur (sorumlu değişimi, pasifleştirme/yeniden aktifleştirme, PIN sıfırlama).
    /// Çağıran, commit sonrası izin önbelleğini temizlemelidir.
    /// </summary>
    public async Task RevokeAll(User user, bool clearPin, string reason, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        foreach (var t in await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null).ToListAsync(ct))
        { t.RevokedAt = now; t.RevokeReason = reason; }
        foreach (var d in await db.TrustedDevices.Where(d => d.UserId == user.Id && d.RevokedAt == null).ToListAsync(ct))
        { d.RevokedAt = now; d.RevokeReason = reason; }
        foreach (var otp in await db.OtpCodes.Where(o => o.UserId == user.Id && o.ConsumedAt == null && o.InvalidatedAt == null).ToListAsync(ct))
            otp.InvalidatedAt = now;
        user.TokenVersion++;
        if (clearPin) user.PinHash = null;
    }
}
