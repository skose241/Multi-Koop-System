using MultiKoop.Api.Common.Security;

namespace MultiKoop.Api.Modules.Auth.Domain;

/// <summary>Tek kullanımlık kod. Yalnızca özet saklanır; kullanıcı başına en fazla bir etkin kod (yenisi eskisini iptal eder).</summary>
public sealed class OtpCode
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    [AuditIgnore] public string CodeHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset? InvalidatedAt { get; set; }
}

/// <summary>
/// Cihaz belirteci: başarılı girişte verilen, kullanıcıya bağlı uzun ömürlü rastgele değer (yalnızca SHA-256 özeti saklanır).
/// Tanınan cihaz kuralı ve güvenlik ağı için <see cref="FailedAttempts"/> (art arda yanlış PIN).
/// </summary>
public sealed class TrustedDevice
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    [AuditIgnore] public string TokenHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokeReason { get; set; }
}

/// <summary>Yenileme belirteci (rotasyonlu). Aynı oturum zinciri <see cref="FamilyId"/> ile bağlıdır; yalnızca SHA-256 özeti saklanır.</summary>
public sealed class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid FamilyId { get; set; }
    public Guid DeviceId { get; set; }
    [AuditIgnore] public string TokenHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Kayan ömür sonu (min(oluşma + 30 gün, mutlak ömür)).</summary>
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>Zincirin mutlak ömür sonu (ilk girişten 90 gün; rotasyonla uzamaz).</summary>
    public DateTimeOffset FamilyExpiresAt { get; set; }
    /// <summary>Doluysa token rotasyonla kullanıldı; yeniden gelirse çalınma tespiti.</summary>
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokeReason { get; set; }
}

public enum LockScope { IpPair, Tc }

/// <summary>Başarısız PIN denemesi (yalnızca TANINMAYAN cihazlardan). Sayaç yerine kayıt: ekleme atomiktir, sayım pencereyle yapılır.</summary>
public sealed class LoginFailure
{
    public Guid Id { get; set; }
    public string TcHash { get; set; } = "";
    public string IpHash { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
}

/// <summary>Uygulanan kilit (TC+IP ya da TC geniş). TC kayıtlı olmasa da aynı kurallarla yazılır (numaralandırma yok).</summary>
public sealed class LoginLock
{
    public Guid Id { get; set; }
    public LockScope Scope { get; set; }
    public string TcHash { get; set; } = "";
    public string? IpHash { get; set; }
    public DateTimeOffset LockedAt { get; set; }
    public DateTimeOffset LockedUntil { get; set; }
}

/// <summary>
/// OTP isteği kuyruğu (transactional outbox). İstek yolunda yalnızca bu satır eklenir (her durumda aynı iş; yanıt süresi sızdırmaz);
/// eşleştirme, kota ve SMS gönderimi arka plan çalışanındadır. Düz TC/telefon saklanmaz (HMAC özetleri).
/// </summary>
public sealed class OtpRequestJob
{
    public Guid Id { get; set; }
    public string TcHash { get; set; } = "";
    public string PhoneHash { get; set; } = "";
    public string IpHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
}

public enum SmsKind { Otp, Alert }

/// <summary>Gönderilmeyi bekleyen uyarı SMS'i (içerik kişisel veri taşımaz; telefon gönderim anında kişiden çözülür).</summary>
public sealed class SmsOutboxItem
{
    public Guid Id { get; set; }
    public Guid PersonId { get; set; }
    public string Type { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
}

/// <summary>Gerçekten gönderilmiş SMS kaydı: kota yalnızca bunları sayar.</summary>
public sealed class SmsLogEntry
{
    public Guid Id { get; set; }
    public Guid PersonId { get; set; }
    public string PhoneHash { get; set; } = "";
    public SmsKind Kind { get; set; }
    public DateTimeOffset SentAt { get; set; }
}
