using System.Text.RegularExpressions;
using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Veterinary.Domain;

namespace MultiKoop.Api.Modules.Veterinary;

/// <summary>Veteriner modülü sınırları (makul üst sınırlar; tek yerde).</summary>
public static class VetLimits
{
    public const decimal MaxQuantity = 100_000m;
    public const decimal MaxUnitPrice = 1_000_000m;
    public const decimal MaxLineAmount = 1_000_000_000m;
    public const decimal MaxPaymentAmount = 1_000_000_000m;
    public const int QuantityDecimals = 3;
    public const int UnitPriceDecimals = 4;
    public const int MaxLines = 50;
    public const int MaxAnimalsPerRecord = 500;
    public const int MaxAllocations = 200;
    /// <summary>Gelecek tarihli işlem/ödeme için saat sapması toleransı (dakika).</summary>
    public const int ClockSkewMinutes = 5;
    public const int MaxNextCheckYears = 3;
}

/// <summary>Küpe numarası: boşluklar atılır, büyük harfe çevrilir (tekillik bu değer üzerindedir).</summary>
public static partial class EarTag
{
    public static string Normalize(string? input) =>
        string.Concat((input ?? "").Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    [GeneratedRegex("^[A-Z0-9-]{4,20}$")]
    private static partial Regex Pattern();

    public static bool IsValid(string normalized) => Pattern().IsMatch(normalized);
}

/// <summary>Tutar ve durum hesapları (saf; DB/saat yok). Satır tutarı <see cref="Money.LineAmount"/> ile TEK yerde hesaplanır.</summary>
public static class VetCalculator
{
    public static decimal LineAmount(decimal quantity, decimal unitPrice) => Money.LineAmount(quantity, unitPrice);

    public static (decimal Service, decimal Medicine, decimal Total) Totals(IEnumerable<(VetItemKind Kind, decimal Amount)> lines)
    {
        decimal service = 0, medicine = 0;
        foreach (var (kind, amount) in lines)
        {
            if (kind == VetItemKind.Service) service += amount; else medicine += amount;
        }
        return (service, medicine, service + medicine);
    }

    /// <summary>Ödenmedi / kısmen / ödendi: ödenen tutardan türetilir. Tutarı sıfır olan işlem ödenmiş sayılır.</summary>
    public static VetPaymentStatus PaymentStatus(decimal total, decimal paid) =>
        paid >= total ? VetPaymentStatus.Paid : paid > 0 ? VetPaymentStatus.Partial : VetPaymentStatus.Unpaid;

    public static decimal Outstanding(decimal total, decimal paid) => Math.Max(0m, total - paid);

    /// <summary>En çok <paramref name="decimals"/> ondalık basamağı var mı?</summary>
    public static bool HasAtMostDecimals(decimal value, int decimals) => Math.Round(value, decimals, MidpointRounding.ToZero) == value;
}

public sealed record OpenVetRecord(Guid RecordId, DateTimeOffset PerformedAt, decimal Outstanding);
public sealed record VetAllocation(Guid RecordId, decimal Amount);

public enum VetAllocationError
{
    None,
    /// <summary>Ödeme, açık borcun toplamını aşıyor (fazla ödeme kabul edilmez).</summary>
    ExceedsBalance,
    /// <summary>Elle verilen dağıtımların toplamı ödeme tutarına eşit değil.</summary>
    SumMismatch,
    /// <summary>Dağıtım, açık olmayan (iptal/ödenmiş/başka müşterinin) bir işleme.</summary>
    UnknownRecord,
    /// <summary>Bir işleme kalan borcundan fazla dağıtım.</summary>
    ExceedsRecordOutstanding,
    /// <summary>Aynı işlem iki kez ya da tutar sıfır/eksi ya da kuruştan küçük.</summary>
    Invalid,
}

public sealed record VetAllocationResult(VetAllocationError Error, IReadOnlyList<VetAllocation> Allocations)
{
    public bool IsOk => Error == VetAllocationError.None;
}

/// <summary>
/// Ödeme dağıtımı (saf). Kural: ödeme tamamen işlemlere dağıtılır, fazla ödeme (alacak bakiyesi) yoktur.
/// Otomatik: en eski ödenmemişten başlayarak (işlem zamanı, sonra kimlik). Elle: kullanıcı tutarları verir; toplam ödeme tutarına eşit olmalıdır.
/// </summary>
public static class VetPaymentAllocator
{
    public static VetAllocationResult Auto(IReadOnlyList<OpenVetRecord> open, decimal amount)
    {
        if (amount <= 0 || Money.Round(amount) != amount) return new(VetAllocationError.Invalid, []);
        var total = open.Sum(r => r.Outstanding);
        if (amount > total) return new(VetAllocationError.ExceedsBalance, []);
        var remaining = amount;
        var result = new List<VetAllocation>();
        foreach (var r in open.Where(r => r.Outstanding > 0).OrderBy(r => r.PerformedAt).ThenBy(r => r.RecordId))
        {
            if (remaining <= 0) break;
            var part = Math.Min(remaining, r.Outstanding);
            result.Add(new VetAllocation(r.RecordId, part));
            remaining -= part;
        }
        return new(VetAllocationError.None, result);
    }

    public static VetAllocationResult Explicit(IReadOnlyList<OpenVetRecord> open, IReadOnlyList<VetAllocation> requested, decimal amount)
    {
        if (amount <= 0 || Money.Round(amount) != amount || requested.Count == 0) return new(VetAllocationError.Invalid, []);
        if (requested.Any(a => a.Amount <= 0 || Money.Round(a.Amount) != a.Amount) || requested.Select(a => a.RecordId).Distinct().Count() != requested.Count)
            return new(VetAllocationError.Invalid, []);
        var byId = open.ToDictionary(r => r.RecordId);
        foreach (var a in requested)
        {
            if (!byId.TryGetValue(a.RecordId, out var rec)) return new(VetAllocationError.UnknownRecord, []);
            if (a.Amount > rec.Outstanding) return new(VetAllocationError.ExceedsRecordOutstanding, []);
        }
        if (requested.Sum(a => a.Amount) != amount) return new(VetAllocationError.SumMismatch, []);
        return new(VetAllocationError.None, requested);
    }
}

/// <summary>
/// Hatırlatma zamanı (saf): kontrol tarihinden BİR GÜN ÖNCE, Türkiye saatiyle sabah (varsayılan 08:00).
/// </summary>
public static class VetReminderSchedule
{
    public const int DefaultHour = 8;

    public static DateTimeOffset SendAt(DateOnly checkDate, int hourLocal = DefaultHour) =>
        TurkeyTime.StartOfDay(checkDate.AddDays(-1)).AddHours(hourLocal);

    public enum Decision { Wait, Send, Expired }

    /// <summary>Gönderilmiş/iptal edilmişse işlem yok; zamanı gelmediyse bekle; kontrol günü geçtiyse süresi dolmuş; aksi halde gönder.</summary>
    public static Decision Decide(DateOnly checkDate, DateTimeOffset sendAt, DateTimeOffset? sentAt, DateTimeOffset? cancelledAt, DateTimeOffset now)
    {
        if (sentAt is not null || cancelledAt is not null) return Decision.Wait;
        if (now < sendAt) return Decision.Wait;
        return TurkeyTime.ToLocalDate(now) > checkDate ? Decision.Expired : Decision.Send;
    }

    /// <summary>Kontrol için hatırlatma kurulur mu? Yalnızca bugünden sonraki tarihler için (bugün/geçmiş için "bir gün önce" anlamsızdır).</summary>
    public static bool ShouldSchedule(DateOnly checkDate, DateTimeOffset now) => checkDate > TurkeyTime.ToLocalDate(now);

    public static string KindText(VetCheckKind kind) => kind switch
    {
        VetCheckKind.Checkup => "kontrol",
        VetCheckKind.NextDose => "sonraki doz",
        VetCheckKind.Vaccination => "aşı",
        _ => "veteriner ziyareti",
    };

    public const string Title = "Veteriner hatırlatması";

    /// <summary>
    /// Bildirim gövdesi: GENEL metin (örn. "Yarın veteriner kontrolünüz var."); küpe numarası, ad, telefon, tutar YOK (push'ta kişisel veri olmaz).
    /// Ayrıntı (hangi hayvan) uygulama içinde "yaklaşan kontroller" ekranındadır.
    /// </summary>
    public static string Body(VetCheckKind kind, DateOnly checkDate, DateOnly today)
    {
        var when = checkDate == today ? "Bugün" : "Yarın";
        var what = kind switch
        {
            VetCheckKind.Checkup => "kontrolünüz",
            VetCheckKind.NextDose => "doz zamanınız",
            VetCheckKind.Vaccination => "aşınız",
            _ => "ziyaretiniz",
        };
        return $"{when} veteriner {what} var.";
    }

    /// <summary>Üst üste bu kadar hatadan sonra hatırlatma iptal edilir ve loglanır.</summary>
    public const int MaxAttempts = 5;

    /// <summary>Hatalı denemeden sonra yeniden deneme gecikmesi: 5 dk, 15 dk, 1 saat, 3 saat (5. başarısızlıkta iptal; ~4,5 saat sürekli hata).</summary>
    public static TimeSpan Backoff(int attempts) => Math.Clamp(attempts, 1, MaxAttempts) switch
    {
        1 => TimeSpan.FromMinutes(5),
        2 => TimeSpan.FromMinutes(15),
        3 => TimeSpan.FromHours(1),
        _ => TimeSpan.FromHours(3),
    };
}
