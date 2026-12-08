namespace MultiKoop.Api.Common.Auditing;

/// <summary>Audit kaydındaki rol göndermesi. Rol adı/anahtarı kişisel veri değildir; <see cref="IsFinancial"/> "mali rol" işaretidir.</summary>
public sealed record AuditRoleRef(Guid Id, string Key, string Name, bool IsFinancial);

/// <summary>
/// Okunabilir işlem ayrıntısı (audit kaydının ayrı <c>details</c> sütunu; <c>changes</c> ham varlık farklarıdır).
/// KVKK: kişi ADI yazılmaz (değişmez kayıt düzeltilemez/silinemez); yalnızca kullanıcı kimliği tutulur, ad kayıt OKUNURKEN
/// güncel kişi kaydından çözülür. TC (maskeli dahil) hiç yazılmaz.
/// </summary>
public sealed record AuditDetails
{
    /// <summary>Hedef kullanıcı (rol atama/kaldırma, kullanıcı açma/pasifleştirme).</summary>
    public Guid? TargetUserId { get; init; }

    /// <summary>İlgili roller (atanan/kaldırılan/paketi değişen).</summary>
    public IReadOnlyList<AuditRoleRef>? Roles { get; init; }

    /// <summary>Rol paketine eklenen / çıkarılan izin kodları.</summary>
    public IReadOnlyList<string>? AddedPermissions { get; init; }
    public IReadOnlyList<string>? RemovedPermissions { get; init; }

    /// <summary>Paket değişikliğinde rolün mali olup olmadığı (önce / sonra).</summary>
    public bool? RoleWasFinancial { get; init; }
    public bool? RoleIsFinancial { get; init; }

    /// <summary>Kullanıcı durumu değişikliğinde yeni durum (Active/Inactive/NotActivated).</summary>
    public string? NewUserStatus { get; init; }

    /// <summary>Kısa Türkçe özet (kişisel veri içermez).</summary>
    public string? Summary { get; init; }
}
