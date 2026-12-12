using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Advance.Domain;

namespace MultiKoop.Api.Modules.Advance;

/// <summary><c>Advance</c> yapılandırma bölümü.</summary>
public sealed class AdvanceOptions
{
    public const string Section = "Advance";

    /// <summary>Henüz kooperatif ayarı girilmemişse onaylanmış avansın ödeme için geçerlilik süresi (gün). Ayar yapıldıktan sonra veritabanındaki değer geçerlidir.</summary>
    public int DefaultExpiryDays { get; set; } = 7;

    /// <summary>Tek avans talebinin en büyük tutarı. Tutara iş sınırı yoktur; bu yalnızca yazım hatasına/taşmaya karşı teknik üst sınırdır.</summary>
    public decimal MaxAmount { get; set; } = 100_000_000m;

    public AdvanceExpiryWorkerOptions Expiry { get; set; } = new();
}

public sealed class AdvanceExpiryWorkerOptions
{
    public bool Enabled { get; set; } = true;
    public int PollSeconds { get; set; } = 300;
}

/// <summary>AllowedAsApprover: talebi açan/hane değil, onay yetkisiyle iptal (yalnızca onaylı avans; gerekçe zorunlu).</summary>
public enum AdvanceCancelDecision { Allowed, AllowedAsApprover, InvalidState, NotAllowed }

/// <summary>Avans kuralları (saf; DB'siz birim testle korunur).</summary>
public static class AdvanceRules
{
    public const int MinExpiryDays = 1;
    public const int MaxExpiryDays = 60;

    public static string? ValidateAmount(decimal amount, decimal maxAmount)
    {
        if (amount <= 0) return "Tutar sıfırdan büyük olmalı.";
        if (!Money.IsCents(amount)) return "Tutar en fazla kuruş (2 ondalık) hassasiyetinde olmalı.";
        if (amount > maxAmount) return $"Tutar en fazla {maxAmount:N0} TL olabilir.";
        return null;
    }

    public static bool IsValidExpiryDays(int days) => days is >= MinExpiryDays and <= MaxExpiryDays;

    /// <summary>
    /// Son ödeme anı: onay gününden (Türkiye saati) itibaren N. günün SONU (gün sonu = ertesi günün 00:00'ı, dahil değil); onay anında sabitlenir.
    /// Örn. 12'sinde onay, N=7: 19'unun 23:59'una kadar ödenir, 20'sinin 00:00'ında süre dolmuştur.
    /// </summary>
    public static DateTimeOffset ExpiresAt(DateTimeOffset approvedAt, int expiryDays) =>
        TurkeyTime.StartOfDay(TurkeyTime.ToLocalDate(approvedAt).AddDays(expiryDays + 1));

    /// <summary>Ödenebilecek son takvim günü (Türkiye): bildirim metnindeki tarih.</summary>
    public static DateOnly LastPayableDay(DateTimeOffset expiresAt) => TurkeyTime.ToLocalDate(expiresAt.AddTicks(-1));

    /// <summary>Son ödeme anına gelindi mi? Tam son anda da ödenmez (süre "içinde" ödenmelidir).</summary>
    public static bool IsExpired(DateTimeOffset expiresAt, DateTimeOffset now) => now >= expiresAt;

    /// <summary>Onaylı ve süresi dolmamış avans ödenebilir.</summary>
    public static bool IsPayable(AdvanceStatus status, DateTimeOffset? expiresAt, DateTimeOffset now) =>
        status == AdvanceStatus.Approved && expiresAt is { } e && !IsExpired(e, now);

    /// <summary>
    /// "Kendi talebini onayladı": onaylayan talebi açan kişiyse YA DA talep onaylayanın kendi hanesine aitse (iş tanımı: her ikisi de işaretlenir).
    /// </summary>
    public static bool IsSelfApproval(Guid approverUserId, Guid requestedByUserId, Guid? approverHouseholdId, Guid requestHouseholdId) =>
        approverUserId == requestedByUserId || (approverHouseholdId is { } h && h == requestHouseholdId);

    /// <summary>Durum geçişleri (tek tablo): son durumlardan çıkış yoktur.</summary>
    public static bool CanTransition(AdvanceStatus from, AdvanceStatus to) => (from, to) switch
    {
        (AdvanceStatus.Requested, AdvanceStatus.Approved or AdvanceStatus.Rejected or AdvanceStatus.Cancelled) => true,
        (AdvanceStatus.Approved, AdvanceStatus.Paid or AdvanceStatus.Cancelled or AdvanceStatus.Expired) => true,
        (AdvanceStatus.Paid, AdvanceStatus.Reversed) => true,
        _ => false,
    };

    /// <summary>
    /// İptal yetkisi: yalnızca Requested/Approved iken; talebi açan kişi ya da (Advance.Request.Own sahibi) hanenin kendisi iptal eder.
    /// Onay yetkisi olan (<paramref name="actorCanApprove"/>) henüz ödenmemiş ONAYLI avansı gerekçeyle iptal edebilir. Ödenen avans iptal edilemez
    /// (yalnızca ayrı "ödemeyi geri al" işlemi).
    /// </summary>
    public static AdvanceCancelDecision EvaluateCancel(AdvanceStatus status, Guid actorUserId, Guid requestedByUserId, bool actorIsHouseholdOwnerWithOwnPermission, bool actorCanApprove = false) =>
        !CanTransition(status, AdvanceStatus.Cancelled) ? AdvanceCancelDecision.InvalidState
        : actorUserId == requestedByUserId || actorIsHouseholdOwnerWithOwnPermission ? AdvanceCancelDecision.Allowed
        : actorCanApprove && status == AdvanceStatus.Approved ? AdvanceCancelDecision.AllowedAsApprover
        : AdvanceCancelDecision.NotAllowed;
}

/// <summary>Avans bildirim metinleri (saf). Push metni türden üretilir (<c>PushText</c>) ve tutar/kişisel veri taşımaz; bunlar uygulama içi ve SMS metnidir.</summary>
public static class AdvanceNotificationText
{
    private static readonly global::System.Globalization.CultureInfo Tr = new("tr-TR");

    public static string Money(decimal amount) => amount.ToString("N2", Tr) + " TL";

    /// <summary>Uygulama içi metinler tutarı gösterir; SMS metinleri tutar ve red gerekçesi İÇERMEZ (SMS operatörden geçer).</summary>
    public static (string Title, string Body, string Sms) Approved(decimal amount, DateTimeOffset expiresAt) =>
        ("Avans onaylandı", $"{Money(amount)} tutarındaki avans talebiniz onaylandı. {AdvanceRules.LastPayableDay(expiresAt):dd.MM.yyyy} tarihine kadar kasadan teslim alabilirsiniz.",
         $"Multi-Koop: Avans talebiniz onaylandı. {AdvanceRules.LastPayableDay(expiresAt):dd.MM.yyyy} tarihine kadar kasadan alabilirsiniz.");

    public static (string Title, string Body, string Sms) Rejected(decimal amount, string reason) =>
        ("Avans reddedildi", $"{Money(amount)} tutarındaki avans talebiniz reddedildi. Gerekçe: {reason}",
         "Multi-Koop: Avans talebiniz reddedildi. Ayrıntı için kooperatifi arayın.");

    public static (string Title, string Body, string Sms) Expired(decimal amount) =>
        ("Avans süresi doldu", $"{Money(amount)} tutarındaki onaylı avansınız süresi içinde alınmadığı için iptal oldu. Gerekirse yeniden talep edebilirsiniz.",
         "Multi-Koop: Onaylı avansınız süresinde alınmadığı için iptal oldu. Gerekirse yeniden talep edin.");

    public static (string Title, string Body, string Sms) CancelledByStaff(decimal amount) =>
        ("Avans talebi iptal edildi", $"{Money(amount)} tutarındaki avans talebiniz kooperatif tarafından iptal edildi.",
         "Multi-Koop: Avans talebiniz kooperatif tarafından iptal edildi.");
}
