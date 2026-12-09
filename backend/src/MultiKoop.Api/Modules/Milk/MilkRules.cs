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

    /// <summary>Toplayıcının geriye dönük en çok kaç gün öncesine (Türkiye günü) kayıt girebileceği. Daha eski kaydı yalnızca <c>Milk.Record.CorrectAny</c> sahibi (muhasebe) girer.</summary>
    public int MaxBackdateDays { get; set; } = 2;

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

/// <summary>Geriye dönük kayıt sınırı (saf; birim testle korunur). Sınır günü dahildir: bugün-2 geçerli, bugün-3 değil.</summary>
public static class MilkBackdateRules
{
    public static bool IsAllowed(DateOnly collectionDate, DateOnly today, int maxBackdateDays) => collectionDate >= today.AddDays(-maxBackdateDays);

    public static string Message(int maxBackdateDays) =>
        $"Toplayıcı en fazla {maxBackdateDays} gün öncesine kadar süt kaydı girebilir; daha eski kayıt için muhasebeye başvurun.";
}

public enum CorrectionDecision { Allowed, NoPermission, NotOwnRecord, SameDayWindowClosed }

/// <summary>
/// Düzeltme yetki kuralı (saf; birim testle korunur). Muhasebe (CorrectAny) dönem kilitlenene kadar her kaydı düzeltir
/// (dönem kontrolü ayrıca yapılır). Süt toplayıcı (CorrectOwn) yalnızca KENDİ girdiği kaydı ve yalnızca kaydın TOPLAMA günü
/// VEYA sisteme girildiği gün (Türkiye günü) içinde düzeltir; toplama günü bugün-2'den eskiyse hiç düzeltemez, muhasebe düzeltir. Başka toplayıcı düzeltemez.
/// </summary>
public static class MilkCorrectionRules
{
    public static CorrectionDecision Evaluate(
        bool canCorrectAny, bool canCorrectOwn, Guid actorUserId, Guid recordCollectorUserId, DateOnly recordCollectionDate, DateTimeOffset recordCreatedAt, DateTimeOffset now, int maxBackdateDays = 2)
    {
        if (canCorrectAny) return CorrectionDecision.Allowed;
        if (!canCorrectOwn) return CorrectionDecision.NoPermission;
        if (actorUserId != recordCollectorUserId) return CorrectionDecision.NotOwnRecord;
        var today = TurkeyTime.ToLocalDate(now);
        // Toplama günü bugün-2'den eskiyse hiçbir durumda düzeltemez; yeniyse toplama günü içinde VEYA kaydın sisteme girildiği gün içinde düzeltebilir.
        if (!MilkBackdateRules.IsAllowed(recordCollectionDate, today, maxBackdateDays)) return CorrectionDecision.SameDayWindowClosed;
        return recordCollectionDate == today || TurkeyTime.ToLocalDate(recordCreatedAt) == today ? CorrectionDecision.Allowed : CorrectionDecision.SameDayWindowClosed;
    }

    public static string Message(CorrectionDecision d) => d switch
    {
        CorrectionDecision.NotOwnRecord => "Bu kaydı başka bir toplayıcı girdi; yalnızca kendi girdiğiniz kaydı düzeltebilirsiniz. Düzeltme için muhasebeye başvurun.",
        CorrectionDecision.SameDayWindowClosed => "Kendi kaydınızı yalnızca süt toplama günü ya da kaydı girdiğiniz gün içinde (ve en fazla 2 gün öncesine kadar) düzeltebilirsiniz; süre geçti. Düzeltme için muhasebeye başvurun.",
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
