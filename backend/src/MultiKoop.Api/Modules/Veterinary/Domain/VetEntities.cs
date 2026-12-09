using MultiKoop.Api.Common.Security;

namespace MultiKoop.Api.Modules.Veterinary.Domain;

public enum AnimalSpecies { Cattle, Sheep, Goat, Buffalo, Horse, Other }
public enum AnimalSex { Female, Male, Unknown }

/// <summary>Hayvanın durumu (satıldı/öldü/kesildi için tarih <see cref="Animal.StatusDate"/>'te tutulur).</summary>
public enum AnimalStatus { Active, Sold, Dead, Slaughtered }

/// <summary>TÜRKVET eşitleme durumu (entegrasyon yayın öncesine bırakıldı; şimdilik hep <see cref="NotSynced"/>).</summary>
public enum TurkvetSyncStatus { NotSynced, Synced, Mismatch, Failed }

public enum VetItemKind { Service, Medicine }

/// <summary>Kalem birimi: hizmet için <see cref="Service"/> (seans/ziyaret), ilaç için paket/doz/ml/adet/gram.</summary>
public enum VetUnit { Service, Package, Dose, Ml, Piece, Gram }

public enum VetPaymentMethod { Cash, BankTransfer, Other }
public enum VetRecordStatus { Active, Cancelled }

/// <summary>Sonraki kontrolün türü (hatırlatma metninde kullanılır).</summary>
public enum VetCheckKind { Checkup, NextDose, Vaccination, Other }

/// <summary>Ödeme durumu: kayıtta SAKLANMAZ; ödeme dağıtımlarından türetilir.</summary>
public enum VetPaymentStatus { Unpaid, Partial, Paid }

/// <summary>
/// Hayvan: küpe numarası ile tanımlanır (normalize: boşluksuz, büyük harf; tekil). Hayvan kayıtları veterinerler arasında ortaktır.
/// Sahip hane YA DA üye dışı müşteridir (tam biri). Sahip değişimi <see cref="AnimalOwnership"/> geçmişinde tutulur.
/// </summary>
public sealed class Animal
{
    public Guid Id { get; set; }
    public string EarTag { get; set; } = "";
    public AnimalSpecies Species { get; set; }
    public string? Breed { get; set; }
    public AnimalSex Sex { get; set; }
    public DateOnly? BirthDate { get; set; }
    [AuditIgnore] public string? Name { get; set; }
    public AnimalStatus Status { get; set; } = AnimalStatus.Active;
    /// <summary>Durumun (satıldı/öldü/kesildi) tarihi; aktifse null.</summary>
    public DateOnly? StatusDate { get; set; }

    public Guid? OwnerHouseholdId { get; set; }
    public Guid? OwnerCustomerId { get; set; }

    public TurkvetSyncStatus TurkvetStatus { get; set; } = TurkvetSyncStatus.NotSynced;
    public DateTimeOffset? TurkvetSyncedAt { get; set; }
    public string? TurkvetRef { get; set; }

    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Sahiplik geçmişi: <see cref="ValidTo"/> null ise güncel. Sahip hane YA DA müşteri.</summary>
public sealed class AnimalOwnership
{
    public Guid Id { get; set; }
    public Guid AnimalId { get; set; }
    public Guid? HouseholdId { get; set; }
    public Guid? CustomerId { get; set; }
    public DateTimeOffset ValidFrom { get; set; }
    public DateTimeOffset? ValidTo { get; set; }
    public Guid ChangedByUserId { get; set; }
    [AuditIgnore] public string? Note { get; set; }
}

/// <summary>
/// Üye dışı müşteri: sisteme girişi yok, yalnızca kaydı oluşturan veteriner görür. KVKK: asgari veri (ad, telefon, isteğe bağlı köy/not);
/// alanlar audit'e değer olarak yazılmaz.
/// </summary>
public sealed class VetCustomer
{
    public Guid Id { get; set; }
    public Guid VetUserId { get; set; }
    [PersonalData] public string Name { get; set; } = "";
    /// <summary>E.164 (+905XXXXXXXXX).</summary>
    [PersonalData] public string Phone { get; set; } = "";
    [PersonalData] public string? Village { get; set; }
    [PersonalData] public string? Note { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Veterinerin kendi hizmet/ilaç kalemi. Tür ve birim oluşturulurken belirlenir, değişmez.</summary>
public sealed class VetPriceItem
{
    public Guid Id { get; set; }
    public Guid VetUserId { get; set; }
    [AuditIgnore] public string Name { get; set; } = "";
    public VetItemKind Kind { get; set; }
    public VetUnit Unit { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Fiyat sürümü: üzerine yazılmaz, yeni satır eklenir (DB tetikleyicisi <c>MKP10</c>). Geçerli fiyat: <see cref="ValidFrom"/> &lt;= an olan en yeni.</summary>
public sealed class VetPriceVersion
{
    public Guid Id { get; set; }
    public Guid PriceItemId { get; set; }
    public decimal Price { get; set; }
    public DateTimeOffset ValidFrom { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Veteriner işlemi. Yalnızca onu giren veterinere aittir. Cari hesap defterine ASLA yazılmaz.
/// Müşteri: hane YA DA üye dışı müşteri. Toplamlar kalemlerden hesaplanıp burada saklanır (rapor için).
/// </summary>
public sealed class VetRecord
{
    public Guid Id { get; set; }
    public Guid VetUserId { get; set; }
    public Guid? HouseholdId { get; set; }
    public Guid? CustomerId { get; set; }
    public DateTimeOffset PerformedAt { get; set; }
    /// <summary>Yapılan işlem/tanı açıklaması (çiftçiye gösterilir).</summary>
    [AuditIgnore] public string Description { get; set; } = "";
    /// <summary>Veterinerin iç notu: ÇİFTÇİYE GÖSTERİLMEZ.</summary>
    [AuditIgnore] public string? InternalNote { get; set; }
    public DateOnly? NextCheckDate { get; set; }
    public VetCheckKind? NextCheckKind { get; set; }
    public decimal ServiceTotal { get; set; }
    public decimal MedicineTotal { get; set; }
    public decimal Total { get; set; }
    public VetRecordStatus Status { get; set; } = VetRecordStatus.Active;
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledByUserId { get; set; }
    [AuditIgnore] public string? CancelReason { get; set; }
    /// <summary>Kaç kez düzeltildi (0 = hiç).</summary>
    public int Revision { get; set; }
    /// <summary>İstemci UUID'si: oluşturma idempotent (veteriner başına tekil).</summary>
    public Guid RequestId { get; set; }
    /// <summary>Kanonik istek içeriğinin SHA-256 özeti (hex): aynı requestId farklı içerikle gelirse 409 (<c>client_id_conflict</c>).</summary>
    public string RequestHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class VetRecordLine
{
    public Guid Id { get; set; }
    public Guid RecordId { get; set; }
    public int SortOrder { get; set; }
    public VetItemKind Kind { get; set; }
    public Guid? PriceItemId { get; set; }
    /// <summary>Ad, birim ve birim fiyat işlem anındaki değerlerdir (snapshot).</summary>
    [AuditIgnore] public string Name { get; set; } = "";
    public VetUnit Unit { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    /// <summary>Satır tutarı = <c>Money.LineAmount(Quantity, UnitPrice)</c> (satır bazında kuruşa yuvarlanmış).</summary>
    public decimal Amount { get; set; }
}

public sealed class VetRecordAnimal
{
    public Guid RecordId { get; set; }
    public Guid AnimalId { get; set; }
}

/// <summary>Düzeltme geçmişi (yalnızca eklenir, <c>MKP13</c>): eski ve yeni içerik (JSON), toplamlar, gerekçe, düzelten, zaman.</summary>
public sealed class VetRecordRevision
{
    public Guid Id { get; set; }
    public Guid RecordId { get; set; }
    /// <summary>Düzeltme sonrası kaydın revizyon numarası (1'den başlar).</summary>
    public int Revision { get; set; }
    [AuditIgnore] public string OldSnapshot { get; set; } = "{}";
    [AuditIgnore] public string NewSnapshot { get; set; } = "{}";
    public decimal OldTotal { get; set; }
    public decimal NewTotal { get; set; }
    [AuditIgnore] public string Reason { get; set; } = "";
    public Guid ChangedByUserId { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
}

/// <summary>
/// Elden ödeme. Tamamen işlemlere dağıtılır (fazla ödeme/alacak bakiyesi YOK): tutar = dağıtımların toplamı.
/// İptalde dağıtımlar silinmez; ödeme iptal işaretlenir ve dağıtımlar sayılmaz (DB tetikleyicisi <c>MKP12</c>: yalnızca iptal alanları, bir kez).
/// </summary>
public sealed class VetPayment
{
    public Guid Id { get; set; }
    public Guid VetUserId { get; set; }
    public Guid? HouseholdId { get; set; }
    public Guid? CustomerId { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    public decimal Amount { get; set; }
    public VetPaymentMethod Method { get; set; }
    [AuditIgnore] public string? Note { get; set; }
    public Guid RequestId { get; set; }
    public string RequestHash { get; set; } = "";
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledByUserId { get; set; }
    [AuditIgnore] public string? CancelReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Ödemenin bir işleme dağıtımı; değiştirilemez (<c>MKP11</c>).</summary>
public sealed class VetPaymentAllocation
{
    public Guid Id { get; set; }
    public Guid PaymentId { get; set; }
    public VetPayment Payment { get; set; } = null!;
    public Guid RecordId { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>
/// Hatırlatma kuyruğu (işlem başına en çok bir satır): sonraki kontrol tarihinden bir gün önce sabah hanenin sorumlusuna uygulama içi bildirim.
/// Tarih değişirse satır güncellenir (yeniden gönderilebilir); iptalde <see cref="CancelledAt"/> işaretlenir. Tekrar gönderim: <see cref="SentAt"/>.
/// </summary>
public sealed class VetReminder
{
    public Guid Id { get; set; }
    public Guid RecordId { get; set; }
    public Guid HouseholdId { get; set; }
    public DateOnly CheckDate { get; set; }
    public VetCheckKind CheckKind { get; set; }
    public DateTimeOffset SendAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    /// <summary>Geçici hatalı denemeler (eşik aşılınca iptal edilir ve loglanır).</summary>
    public int Attempts { get; set; }
    /// <summary>Hatalı denemeden sonra en erken yeniden deneme zamanı (geri çekilme).</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Veterinerin bir hayvan hakkındaki ÖZEL notu: her veteriner yalnızca kendi notunu görür/yazar (hayvan kaydı ortak, notlar değil).
/// Metin audit'e yazılmaz.
/// </summary>
public sealed class VetAnimalNote
{
    public Guid AnimalId { get; set; }
    public Guid VetUserId { get; set; }
    [AuditIgnore] public string Notes { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; }
}
