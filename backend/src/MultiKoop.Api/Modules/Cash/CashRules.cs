using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Cash.Domain;

namespace MultiKoop.Api.Modules.Cash;

/// <summary><c>Cash</c> yapılandırma bölümü.</summary>
public sealed class CashOptions
{
    public const string Section = "Cash";

    /// <summary>Kasadaki tek bir tutar alanının (açılış, sayım, hareket) en büyük değeri (yazım hatasına karşı).</summary>
    public decimal MaxAmount { get; set; } = 100_000_000m;
}

/// <summary>Kasa kuralları (saf; DB'siz birim testle korunur).</summary>
public static class CashRules
{
    /// <summary>Açılış/sayım tutarı: negatif olamaz (0 geçerli: kasa boş).</summary>
    public static string? ValidateBalanceAmount(decimal amount, decimal max)
    {
        if (amount < 0) return "Tutar negatif olamaz.";
        if (!Money.IsCents(amount)) return "Tutar en fazla kuruş (2 ondalık) hassasiyetinde olmalı.";
        if (amount > max) return $"Tutar en fazla {max:N0} TL olabilir.";
        return null;
    }

    /// <summary>Hareket tutarı: sıfırdan büyük.</summary>
    public static string? ValidateMovementAmount(decimal amount, decimal max)
    {
        if (amount <= 0) return "Tutar sıfırdan büyük olmalı.";
        return ValidateBalanceAmount(amount, max);
    }

    public static CashDirection DirectionOf(CashMovementType type) => type == CashMovementType.ManualIn ? CashDirection.In : CashDirection.Out;

    /// <summary>Beklenen nakit = açılış + girişler - çıkışlar.</summary>
    public static decimal Expected(decimal opening, IEnumerable<(CashDirection Direction, decimal Amount)> movements) =>
        opening + movements.Sum(m => m.Direction == CashDirection.In ? m.Amount : -m.Amount);

    /// <summary>Sayılan - beklenen: negatif eksik, pozitif fazla.</summary>
    public static decimal Difference(decimal counted, decimal expected) => counted - expected;

    /// <summary>Elle çıkış beklenen nakitten büyük olamaz (kasada olmayan para çıkarılamaz).</summary>
    public static bool CanPayOut(decimal expected, decimal amount) => amount <= expected;

    /// <summary>Açık kasa günü bugüne (Türkiye takvim günü) ait değil: önce o gün kapatılmalıdır.</summary>
    public static bool IsStale(DateOnly businessDate, DateOnly today) => businessDate != today;

    /// <summary>Açılış farkı: açılış tutarı - önceki kapanışın sayılan tutarı (ilk gün için null).</summary>
    public static decimal? OpeningDifference(decimal opening, decimal? previousCounted) => previousCounted is { } p ? opening - p : null;

    /// <summary>Elle hareket açıklaması zorunlu (3-300 karakter, kırpılmış); geçerliyse null.</summary>
    public static string? ValidateManualDescription(string? description) =>
        string.IsNullOrWhiteSpace(description) || description.Trim().Length < 3 ? "Açıklama (en az 3 karakter) zorunludur."
        : description.Trim().Length > 300 ? "Açıklama en fazla 300 karakter olabilir." : null;
}
