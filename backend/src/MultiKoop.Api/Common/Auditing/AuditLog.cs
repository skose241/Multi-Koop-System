namespace MultiKoop.Api.Common.Auditing;

/// <summary>
/// Değiştirilemez işlem kaydı (PostgreSQL trigger'ı UPDATE/DELETE/TRUNCATE'i reddeder).
/// Kim yaptı (<see cref="ActorUserId"/>) ve kimin adına (<see cref="OnBehalfOfHouseholdId"/>) ayrı alanlardır.
/// </summary>
public sealed class AuditLog
{
    public Guid Id { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    /// <summary>İşlemi yapan kullanıcı (kurulum/sistem işlemlerinde null).</summary>
    public Guid? ActorUserId { get; set; }
    /// <summary>Adına işlem yapılan hane.</summary>
    public Guid? OnBehalfOfHouseholdId { get; set; }
    public string Operation { get; set; } = "";
    public bool Success { get; set; }
    public string? ErrorCode { get; set; }
    /// <summary>Çalışanın kendi talebini onaylaması (yönetim kurulu filtreler). Onay akışları (sonraki fazlar) işaretler.</summary>
    public bool IsSelfApproval { get; set; }
    public string? Note { get; set; }
    /// <summary>Okunabilir ayrıntı (<see cref="AuditDetails"/> JSON'u; jsonb). Rol/izin işlemlerinde rol, hedef kullanıcı kimliği, izin farkı.</summary>
    public string? Details { get; set; }
    /// <summary>Varlık bazında eski/yeni değerler (jsonb). Kişisel alanlar için yalnızca "değişti"; TC hiç yok.</summary>
    public string Changes { get; set; } = "[]";
}
