using MultiKoop.Api.Common.Security;

namespace MultiKoop.Api.Modules.Access.Domain;

/// <summary>Kişi: hane sorumlusu da personel de bir kişidir. TC şifreli saklanır, arama HMAC özetiyle yapılır.</summary>
public sealed class Person
{
    public Guid Id { get; set; }

    [PersonalData] public string FullName { get; set; } = "";

    /// <summary>AES-GCM ile şifreli TC (sürüm bilgisi içinde). Audit'e girmez.</summary>
    [AuditIgnore] public string NationalIdEncrypted { get; set; } = "";

    /// <summary>TC'nin HMAC-SHA256 özeti (tekil, arama için). Audit'e girmez.</summary>
    [AuditIgnore] public string NationalIdHash { get; set; } = "";

    /// <summary>Kanonik biçim E.164 +905XXXXXXXXX; tekil (aynı telefon iki kişide olamaz).</summary>
    [PersonalData] public string Phone { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Hesap durumu: NotActivated = PIN yok (ilk giriş OTP ile), Active, Inactive (giriş ve OTP kapalı).</summary>
public enum UserStatus { NotActivated, Active, Inactive }

/// <summary>Kişiye bağlı giriş hesabı (giriş tanımlayıcısı kişinin TC'sidir). Kişi başına en fazla bir kullanıcı.</summary>
public sealed class User
{
    public Guid Id { get; set; }
    public Guid PersonId { get; set; }
    public Person Person { get; set; } = null!;
    public UserStatus Status { get; set; } = UserStatus.NotActivated;
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>PIN özeti (Identity PasswordHasher + sunucu anahtarıyla mühürlü). Null = geçerli PIN yok (OTP ile belirlenir). Audit'e girmez.</summary>
    [AuditIgnore] public string? PinHash { get; set; }
    public DateTimeOffset? PinSetAt { get; set; }

    /// <summary>Son başarılı giriş/PIN belirleme (art arda geniş kilit sayımı bundan sonrasını sayar).</summary>
    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>Erişim belirtecindeki "tv" talebiyle eşleşmelidir; artırılınca eski erişim belirteçleri hemen geçersiz olur.</summary>
    public int TokenVersion { get; set; }

    public List<UserRole> Roles { get; set; } = [];
}

/// <summary>Rol = izin paketi. <see cref="Key"/> seed için kararlı tanımlayıcıdır; yetki kontrolünde ASLA kullanılmaz.</summary>
public sealed class Role
{
    public Guid Id { get; set; }
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Seed ile gelen rol (silinemez).</summary>
    public bool IsSystem { get; set; }

    /// <summary>Doğruysa bu role mali izin eklenemez (sistem sahibi kuralı; belge: Alınan Kararlar 2).</summary>
    public bool ForbidsFinancialPermissions { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public List<RolePermission> Permissions { get; set; } = [];
}

public sealed class RolePermission
{
    public Guid RoleId { get; set; }
    public string PermissionCode { get; set; } = "";
}

public sealed class UserRole
{
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
    public DateTimeOffset AssignedAt { get; set; }
}
