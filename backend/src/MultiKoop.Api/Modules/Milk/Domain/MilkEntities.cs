using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Modules.Milk.Domain;

/// <summary>Sağım: günde iki toplama.</summary>
public enum MilkSession { Morning, Evening }

/// <summary>Okunan değerin kaynağı: ölçüm cihazı ya da elle giriş.</summary>
public enum MilkSource { Device, Manual }

/// <summary>
/// Süt kaydı: hane + Türkiye günü + sağım başına TEK kayıt (DB tekil kısıtı). <see cref="ReadKg"/> (okunan değer) HİÇ değişmez;
/// düzeltme <see cref="CorrectedKg"/> alanına yazılır ve her düzeltme ayrı satır olarak <see cref="MilkCorrection"/>'da tutulur.
/// Cari hesaba yansıma: kaynak modül "Milk", kaynak kayıt = <see cref="Id"/>, revizyon = <see cref="Revision"/>.
/// </summary>
public sealed class MilkRecord
{
    public Guid Id { get; set; }

    /// <summary>İstemcide üretilen UUID (idempotency; tekil).</summary>
    public Guid ClientId { get; set; }

    public Guid HouseholdId { get; set; }

    /// <summary>Süt toplama günü (Türkiye takvim günü).</summary>
    public DateOnly CollectionDate { get; set; }
    public MilkSession Session { get; set; }

    /// <summary>Okunan değer (kg); cihazdan ya da elle. Değişmez.</summary>
    public decimal ReadKg { get; set; }
    public MilkSource Source { get; set; }

    /// <summary>Cihaz kaynaklı okumanın cihaz/okuma başvurusu (Source = Device ise dolu).</summary>
    public string? DeviceReadingId { get; set; }

    /// <summary>Düzeltilmiş değer (kg); hiç düzeltilmediyse null. Geçerli değer: <see cref="EffectiveKg"/>.</summary>
    public decimal? CorrectedKg { get; set; }

    /// <summary>Kaç kez düzeltildi (0 = hiç). Cari hesaptaki kaynak revizyonuyla aynıdır.</summary>
    public int Revision { get; set; }

    /// <summary>Kaydı giren toplayıcı (kullanıcı).</summary>
    public Guid CollectorUserId { get; set; }

    /// <summary>Kayıt, toplayıcının o anki güzergahlarında olmayan haneye mi girildi (sunucu belirler).</summary>
    public bool IsOffRoute { get; set; }

    /// <summary>İstemcinin ölçüm zamanı (offline kayıtlarda gerçek ölçüm anı).</summary>
    public DateTimeOffset MeasuredAt { get; set; }

    /// <summary>Sunucuya yazıldığı an ("aynı gün düzeltme" kuralı bunun Türkiye gününe bakar).</summary>
    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastCorrectedAt { get; set; }

    public decimal EffectiveKg => CorrectedKg ?? ReadKg;
}

/// <summary>Her düzeltme ayrı satırdır: eski değer, yeni değer, düzelten kişi, gerekçe, zaman.</summary>
public sealed class MilkCorrection
{
    public Guid Id { get; set; }
    public Guid MilkRecordId { get; set; }

    /// <summary>1'den başlar; kaydın <see cref="MilkRecord.Revision"/> değeriyle aynı.</summary>
    public int Revision { get; set; }
    public decimal OldKg { get; set; }
    public decimal NewKg { get; set; }
    public string Reason { get; set; } = "";
    public Guid CorrectedByUserId { get; set; }
    public DateTimeOffset CorrectedAt { get; set; }
}

/// <summary>Güzergah: sıralı hane listesi + atanmış toplayıcılar.</summary>
public sealed class MilkRoute
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Bir hane en çok bir güzergahta (hane tekil). <see cref="SortOrder"/> güzergah içi sıradır (1'den).</summary>
public sealed class MilkRouteHousehold
{
    public Guid RouteId { get; set; }
    public Guid HouseholdId { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>Güzergaha atanmış toplayıcı. Bir toplayıcının birden çok güzergahı, bir güzergahın birden çok toplayıcısı olabilir.</summary>
public sealed class MilkRouteCollector
{
    public Guid RouteId { get; set; }
    public Guid UserId { get; set; }
}
