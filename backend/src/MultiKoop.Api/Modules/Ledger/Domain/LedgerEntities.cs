using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Modules.Ledger.Domain;

/// <summary>Kaydın yönü, hane (çiftçi) hesabı açısından: Credit = alacak (kooperatif haneye borçlu), Debit = borç (haneden düşülen).</summary>
public enum LedgerDirection { Credit, Debit }

/// <summary>
/// Kaydın türü (hakedişin hangi kovaya gireceğini belirler). Ters kayıt, orijinalin kategorisini taşır ve yönü tersidir;
/// böylece kovanın net toplamı düzeltmeyi yansıtır.
/// </summary>
public enum LedgerCategory
{
    /// <summary>Süt alacağı (alacak; Faz 3).</summary>
    MilkEarning,
    /// <summary>Modül kesintisi: veresiye, yem, gübre/ilaç, su/makine bedeli vb. (borç).</summary>
    ModuleCharge,
    /// <summary>Çiftçiye yapılan ödeme (borç: kooperatifin borcunu düşer).</summary>
    Payout,
    /// <summary>Açılış bakiyesi (Excel ile; alacak ya da borç).</summary>
    OpeningBalance,
    /// <summary>Önceki dönemden devir (kapanışta otomatik; alacak ya da borç).</summary>
    CarryOver,
}

/// <summary>Fatura kesim birimi (CLAUDE.md): çuval, paket, saat, kg.</summary>
public enum LedgerUnit { Bag, Package, Hour, Kg }

/// <summary>Çiftçiye ödemenin şekli (nakit/banka); yalnızca ödeme kayıtlarında.</summary>
public enum LedgerPaymentMethod { Cash, Bank }

public enum PeriodStatus { Open, Closed }

/// <summary>
/// Cari hesap defteri kaydı. YALNIZCA EKLENİR: veritabanı tetikleyicisi UPDATE/DELETE/TRUNCATE'i reddeder.
/// Düzeltme, <see cref="ReversesEntryId"/> ile orijinale bağlı ters kayıtla yapılır.
/// </summary>
public sealed class LedgerEntry
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public Guid PeriodId { get; set; }

    /// <summary>İşlemin iş zamanı (UTC an); dönem, Türkiye saatindeki gününe göre belirlenir.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    public LedgerDirection Direction { get; set; }
    public LedgerCategory Category { get; set; }

    /// <summary>Her zaman pozitif, kuruş hassasiyetinde; yön <see cref="Direction"/> ile verilir.</summary>
    public decimal Amount { get; set; }

    public LedgerUnit? Unit { get; set; }
    public decimal? Quantity { get; set; }

    /// <summary>İşlem anındaki birim fiyat (snapshot; sonradan fiyat değişse de bu değer değişmez).</summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>Kaynak modül (<see cref="LedgerSources"/>) + kaynak kayıt + tür + revizyon: tekil (idempotency anahtarı).</summary>
    public string SourceModule { get; set; } = "";
    public Guid SourceRecordId { get; set; }
    public int SourceRevision { get; set; }

    public string? Description { get; set; }

    /// <summary>Ödeme şekli (yalnızca <see cref="LedgerCategory.Payout"/> kayıtlarında).</summary>
    public LedgerPaymentMethod? PaymentMethod { get; set; }

    /// <summary>İşlemi yapan kullanıcı (sistem işlerinde null).</summary>
    public Guid? ActorUserId { get; set; }

    /// <summary>İşlemin adına yapıldığı hane ("kim adına").</summary>
    public Guid OnBehalfOfHouseholdId { get; set; }

    /// <summary>Bu kayıt bir ters kayıtsa, ters çevrilen orijinal kayıt (her kayıt en çok bir kez ters çevrilir).</summary>
    public Guid? ReversesEntryId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public decimal SignedAmount => Direction == LedgerDirection.Credit ? Amount : -Amount;
}

/// <summary>
/// Hakediş dönemi. Sınırlar oluşturulurken sabitlenir (sonradan ayar değişse de değişmez); Türkiye saatiyle gün sınırları
/// (<see cref="StartDate"/>/<see cref="EndDate"/> dahil). Kapalı dönem kilitlidir.
/// </summary>
public sealed class SettlementPeriod
{
    public Guid Id { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public PeriodStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedByUserId { get; set; }
}

/// <summary>Tek satırlık (Id=1) kooperatif ayarı: dönem başlangıç günü. Yalnızca gelecekte oluşturulacak dönemleri etkiler.</summary>
public sealed class PeriodSettings
{
    public const int SingletonId = 1;
    public int Id { get; set; } = SingletonId;
    public int StartDay { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}

/// <summary>Deftere yazabilen kaynak modüller. Veteriner kayıtları cari deftere GİRMEZ: listede yoktur.</summary>
public static class LedgerSources
{
    public const string Milk = "Milk";
    public const string Shop = "Shop";
    public const string Advance = "Advance";
    public const string Feed = "Feed";
    public const string Goods = "Goods";
    public const string Water = "Water";
    public const string Machine = "Machine";
    /// <summary>Hakediş (devir kayıtları) ve çiftçiye ödeme.</summary>
    public const string Settlement = "Settlement";
    public const string OpeningBalance = "OpeningBalance";
    /// <summary>Ters kayıtlar.</summary>
    public const string Ledger = "Ledger";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
        { Milk, Shop, Advance, Feed, Goods, Water, Machine, Settlement, OpeningBalance, Ledger };
}
