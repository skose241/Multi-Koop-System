using MultiKoop.Api.Common;

namespace MultiKoop.Api.Modules.Shop;

/// <summary><c>Shop</c> yapılandırma bölümü.</summary>
public sealed class ShopOptions
{
    public const string Section = "Shop";

    /// <summary>Bir veresiye fişinin en büyük tutarı (yazım hatasına karşı üst sınır).</summary>
    public decimal MaxSaleAmount { get; set; } = 1_000_000m;

    /// <summary>Alışveriş tarihinin en çok kaç gün geriye girilebileceği (süt kaydıyla aynı: 2).</summary>
    public int MaxBackdateDays { get; set; } = 2;
}

public enum SaleCancelDecision { Allowed, NotOwnSale, SameDayWindowClosed }

/// <summary>Veresiye satış kuralları (saf; DB'siz birim testle korunur).</summary>
public static class ShopRules
{
    public const int MaxReceiptLength = 50;

    /// <summary>Hata mesajı; geçerliyse null. Tutar sıfırdan büyük, en fazla kuruş hassasiyetinde ve üst sınırı aşmayan.</summary>
    public static string? ValidateAmount(decimal amount, decimal maxAmount)
    {
        if (amount <= 0) return "Tutar sıfırdan büyük olmalı.";
        if (!Money.IsCents(amount)) return "Tutar en fazla kuruş (2 ondalık) hassasiyetinde olmalı.";
        if (amount > maxAmount) return $"Tek fişte en fazla {maxAmount:N2} TL girilebilir.";
        return null;
    }

    /// <summary>Fiş no: kırpılır, iç boşluklar tek boşluğa iner, büyük harfe çevrilir; boşsa null (karşılaştırma büyük/küçük harf duyarsız olsun).</summary>
    public static string? NormalizeReceiptNo(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    }

    /// <summary>
    /// Sınır günü dahildir: bugün-2 geçerli, bugün-3 değil (süt kaydıyla aynı kural). <paramref name="canEnterAnyDate"/> (muhasebe) olanın geriye sınırı yoktur;
    /// yalnızca kaydın düşeceği dönemin açık olması gerekir (ayrıca denetlenir). Gelecek tarih hiçbir zaman girilemez (çağıran denetler).
    /// </summary>
    public static bool IsBackdateAllowed(DateOnly saleDate, DateOnly today, int maxBackdateDays, bool canEnterAnyDate = false) =>
        canEnterAnyDate || saleDate >= today.AddDays(-maxBackdateDays);

    public static string BackdateMessage(int maxBackdateDays) =>
        $"Veresiye satış en fazla {maxBackdateDays} gün öncesine kadar girilebilir; daha eski tarih için muhasebeye başvurun (muhasebe, açık dönem içindeki herhangi bir tarihe girebilir).";

    /// <summary>
    /// Cari kaydın iş zamanı: bugünse şimdi; geçmiş günse o günün Türkiye saatiyle 12:00'ı (gün içinde kalır, dönem belirlenimli olur).
    /// </summary>
    public static DateTimeOffset OccurredAt(DateOnly saleDate, DateTimeOffset now) =>
        saleDate == TurkeyTime.ToLocalDate(now) ? now : TurkeyTime.StartOfDay(saleDate).AddHours(12);

    /// <summary>
    /// İptal yetkisi: muhasebe ters kayıt yetkisi sahibi her zaman (dönem kuralları ayrıca işler); kasiyer yalnızca KENDİ girdiği
    /// satışı ve yalnızca satışı sisteme girdiği gün (Türkiye günü) içinde iptal eder.
    /// </summary>
    public static SaleCancelDecision EvaluateCancel(bool canReverseAny, Guid actorUserId, Guid saleCreatedByUserId, DateTimeOffset saleCreatedAt, DateTimeOffset now)
    {
        if (canReverseAny) return SaleCancelDecision.Allowed;
        if (actorUserId != saleCreatedByUserId) return SaleCancelDecision.NotOwnSale;
        return TurkeyTime.ToLocalDate(saleCreatedAt) == TurkeyTime.ToLocalDate(now) ? SaleCancelDecision.Allowed : SaleCancelDecision.SameDayWindowClosed;
    }

    public static string CancelMessage(SaleCancelDecision d) => d switch
    {
        SaleCancelDecision.NotOwnSale => "Bu satışı başka bir kasiyer girdi; yalnızca kendi girdiğiniz satışı iptal edebilirsiniz. İptal için muhasebeye başvurun.",
        SaleCancelDecision.SameDayWindowClosed => "Kendi satışınızı yalnızca girdiğiniz gün içinde iptal edebilirsiniz; süre geçti. İptal için muhasebeye başvurun.",
        _ => "Bu işlem için yetkiniz yok.",
    };

    /// <summary>Defter açıklaması (hane dökümünde görünür): "Veresiye alışveriş - Fiş X: açıklama".</summary>
    public static string LedgerDescription(string? receiptNo, string? description)
    {
        var text = "Veresiye alışveriş";
        if (receiptNo is not null) text += $" - Fiş {receiptNo}";
        if (!string.IsNullOrWhiteSpace(description)) text += $": {description.Trim()}";
        return text.Length <= 500 ? text : text[..500];
    }
}
