using System.Globalization;
using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Milk.Domain;

namespace MultiKoop.Api.Modules.Milk;

/// <summary><c>Milk</c> yapılandırma bölümü.</summary>
public sealed class MilkOptions
{
    public const string Section = "Milk";

    /// <summary>Tek sağımda (bir hane, bir kayıt) kabul edilen en büyük miktar (kg); aşan değer reddedilir.</summary>
    public decimal MaxKgPerSession { get; set; } = 2000m;

    /// <summary>Toplu (offline eşitleme) gönderimde tek istekteki en çok kayıt.</summary>
    public int MaxBatchSize { get; set; } = 200;

    /// <summary>İstemci ölçüm zamanının sunucu saatinden en çok ne kadar ileride olabileceği (saat farkı toleransı, dakika).</summary>
    public int ClockSkewMinutes { get; set; } = 5;

    public MockDeviceOptions MockDevice { get; set; } = new();
}

public sealed class MockDeviceOptions
{
    /// <summary>Doluysa sahte cihaz hep bu değeri okur (deterministik; testler). Boşsa rastgele ama makul değer.</summary>
    public decimal? FixedKg { get; set; }
    public decimal MinKg { get; set; } = 3m;
    public decimal MaxKg { get; set; } = 60m;
}

/// <summary>Süt miktarı kuralları (saf; birim testle korunur).</summary>
public static class MilkQuantityRules
{
    /// <summary>Hata mesajı; geçerliyse null. Miktar: sıfırdan büyük, en fazla 3 ondalık, üst sınırı aşmayan.</summary>
    public static string? Validate(decimal kg, decimal maxKg)
    {
        if (kg <= 0) return "Miktar sıfırdan büyük olmalı.";
        if (Math.Round(kg, 3) != kg) return "Miktar en fazla 3 ondalık basamaklı olmalı.";
        if (kg > maxKg) return $"Tek sağımda en fazla {maxKg.ToString("0.###", Tr)} kg girilebilir.";
        return null;
    }

    public static readonly CultureInfo Tr = new("tr-TR");

    /// <summary>"23,5" biçimi (Türkçe ondalık virgül, gereksiz sıfır yok).</summary>
    public static string FormatKg(decimal kg) => kg.ToString("0.0##", Tr);
}

public static class MilkSessions
{
    public static string Label(MilkSession s) => s == MilkSession.Morning ? "sabah" : "akşam";
    public static string LabelCapital(MilkSession s) => s == MilkSession.Morning ? "Sabah" : "Akşam";

    /// <summary>
    /// Cari kaydın iş zamanı: toplama gününün Türkiye saatiyle sabah 06:00 / akşam 18:00'i. Sabit tutulur ki fiyat ve dönem
    /// (Türkiye günü) istemci saatinden bağımsız, deterministik belirlensin.
    /// </summary>
    public static DateTimeOffset LedgerTime(DateOnly date, MilkSession s) => TurkeyTime.StartOfDay(date).AddHours(s == MilkSession.Morning ? 6 : 18);
}

public enum CorrectionDecision { Allowed, NoPermission, NotOwnRecord, SameDayWindowClosed }

/// <summary>
/// Düzeltme yetki kuralı (saf; birim testle korunur). Muhasebe (CorrectAny) dönem kilitlenene kadar her kaydı düzeltir
/// (dönem kontrolü ayrıca yapılır). Süt toplayıcı (CorrectOwn) yalnızca KENDİ girdiği kaydı ve yalnızca kaydın sisteme girildiği
/// Türkiye günü içinde düzeltir; başka toplayıcı düzeltemez.
/// </summary>
public static class MilkCorrectionRules
{
    public static CorrectionDecision Evaluate(
        bool canCorrectAny, bool canCorrectOwn, Guid actorUserId, Guid recordCollectorUserId, DateTimeOffset recordCreatedAt, DateTimeOffset now)
    {
        if (canCorrectAny) return CorrectionDecision.Allowed;
        if (!canCorrectOwn) return CorrectionDecision.NoPermission;
        if (actorUserId != recordCollectorUserId) return CorrectionDecision.NotOwnRecord;
        return TurkeyTime.ToLocalDate(recordCreatedAt) == TurkeyTime.ToLocalDate(now) ? CorrectionDecision.Allowed : CorrectionDecision.SameDayWindowClosed;
    }

    public static string Message(CorrectionDecision d) => d switch
    {
        CorrectionDecision.NotOwnRecord => "Bu kaydı başka bir toplayıcı girdi; yalnızca kendi girdiğiniz kaydı düzeltebilirsiniz. Düzeltme için muhasebeye başvurun.",
        CorrectionDecision.SameDayWindowClosed => "Kendi kaydınızı yalnızca girdiğiniz gün içinde düzeltebilirsiniz; gün geçti. Düzeltme için muhasebeye başvurun.",
        _ => "Bu işlem için yetkiniz yok.",
    };
}

/// <summary>Süt bildirimi metinleri (saf). İçerik: miktar hanenin kendi bilgisidir; ad/TC/telefon YOKTUR.</summary>
public static class MilkNotificationText
{
    private static string When(DateOnly date, DateOnly today, MilkSession s) =>
        date == today ? $"Bugün {MilkSessions.Label(s)}" : $"{date:dd.MM.yyyy} {MilkSessions.Label(s)}";

    public static (string Title, string Body) Recorded(DateOnly date, DateOnly today, MilkSession s, decimal kg) =>
        ("Süt kaydı", $"{When(date, today, s)} {MilkQuantityRules.FormatKg(kg)} kg süt kaydedildi.");

    public static (string Title, string Body) Corrected(DateOnly date, DateOnly today, MilkSession s, decimal oldKg, decimal newKg) =>
        ("Süt kaydı düzeltildi", $"{When(date, today, s)} süt kaydı düzeltildi: {MilkQuantityRules.FormatKg(oldKg)} → {MilkQuantityRules.FormatKg(newKg)} kg.");

    /// <summary>Toplu (offline) gönderimde aynı haneye birden çok kayıt: tek bildirim.</summary>
    public static (string Title, string Body) RecordedMany(int count, decimal totalKg, DateOnly from, DateOnly to) =>
        ("Süt kayıtları", from == to
            ? $"{from:dd.MM.yyyy} tarihinde {count} süt kaydı eklendi, toplam {MilkQuantityRules.FormatKg(totalKg)} kg."
            : $"{from:dd.MM.yyyy} - {to:dd.MM.yyyy} arasında {count} süt kaydı eklendi, toplam {MilkQuantityRules.FormatKg(totalKg)} kg.");
}
