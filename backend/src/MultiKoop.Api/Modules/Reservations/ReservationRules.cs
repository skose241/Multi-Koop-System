using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Modules.Reservations.Domain;

namespace MultiKoop.Api.Modules.Reservations;

/// <summary><c>Reservations</c> yapılandırma bölümü.</summary>
public sealed class ReservationOptions
{
    public const string Section = "Reservations";

    /// <summary>Henüz kooperatif ayarı girilmemişse geçerli değerler (ayar yapıldıktan sonra veritabanındaki değer geçerlidir).</summary>
    public decimal DefaultWaterMaxHours { get; set; } = 4m;
    /// <summary>Aynı hane + aynı kuyuda iki rezervasyon arası en az süre (saat): 10 gün = 240.</summary>
    public int DefaultWaterMinGapHours { get; set; } = 240;
    public int DefaultHorizonDays { get; set; } = 30;
    public int DefaultFarmerCancelHoursBefore { get; set; } = 12;

    public ReservationExpiryWorkerOptions Expiry { get; set; } = new();
}

public sealed class ReservationExpiryWorkerOptions
{
    public bool Enabled { get; set; } = true;
    public int PollSeconds { get; set; } = 60;
}

/// <summary>Kural ihlali: API hata kodu + mesaj (saf kurallar ApiException üretmez; çağıran fırlatır).</summary>
public sealed record RuleError(string Code, string Message);

/// <summary>Efektif sınırlar: boş değer = sınır yok.</summary>
public sealed record ResourceLimits(decimal? MaxHours, int? MinGapHours);

/// <summary>Kuyu ve makine ortak ayar görünümü (saf kurallara geçirilir).</summary>
public sealed record ReservationSettingsValues(decimal WaterMaxHours, int WaterMinGapHours, int HorizonDays, int FarmerCancelHoursBefore);

public enum ReservationCancelDecision { Allowed, AllowedAsStaff, InvalidState, TooLate, NotAllowed }

/// <summary>
/// Rezervasyon kuralları (saf; DB'siz birim testle korunur). Tüm saat denetimleri Türkiye saatine göredir (Türkiye sabit +03:00;
/// yaz/kış saati geçişi yoktur ama dönüşüm yine de <see cref="TurkeyTime"/> üzerinden yapılır).
/// </summary>
public static class ReservationRules
{
    public const int StepMinutes = 30;
    public const decimal MinHours = 1m;
    /// <summary>Tek rezervasyonun teknik üst sınırı (çalışan aşımı da bunu geçemez): 24 saat.</summary>
    public const decimal TechnicalMaxHours = 24m;
    /// <summary>Gerçekleşen kullanımın en kısa / en uzun süresi.</summary>
    public const decimal MinActualHours = 0.5m;
    public const decimal MaxActualHours = 24m;
    /// <summary>Gerçek başlangıç, rezervasyon başlangıcından en çok bu kadar önce olabilir.</summary>
    public const int ActualStartEarlySlackHours = 24;

    public const decimal MinWaterMaxHours = 1m;
    public const int MaxHorizonDays = 365;

    private static readonly long StepTicks = TimeSpan.FromMinutes(StepMinutes).Ticks;

    /// <summary>Anın Türkiye saatinde :00 ya da :30 olup olmadığı (saniye ve altı sıfır).</summary>
    public static bool IsOnStep(DateTimeOffset instant) => TurkeyTime.ToLocal(instant).Ticks % StepTicks == 0;

    /// <summary>Saat sayısı (yarım saat adımlı olduğundan tam bölünür).</summary>
    public static decimal HoursOf(DateTimeOffset start, DateTimeOffset end) => (decimal)(end - start).Ticks / TimeSpan.TicksPerHour;

    /// <summary>
    /// Talep saatinin biçimi: bitiş &gt; başlangıç, her ikisi yarım saat adımında, en az 1 saat, en çok 24 saat; başlangıç şimdiden sonra ve en çok
    /// <paramref name="horizonDays"/> gün ileride. Gece yarısını aşabilir.
    /// </summary>
    public static RuleError? ValidateSlot(DateTimeOffset start, DateTimeOffset end, DateTimeOffset now, int horizonDays)
    {
        if (end <= start) return Invalid("Bitiş, başlangıçtan sonra olmalı.");
        if (!IsOnStep(start) || !IsOnStep(end)) return Invalid("Saatler yarım saat adımıyla (örn. 14:00 ya da 14:30) seçilmelidir.");
        var hours = HoursOf(start, end);
        if (hours < MinHours) return Invalid("Rezervasyon en az 1 saat olmalı.");
        if (hours > TechnicalMaxHours) return Invalid($"Tek rezervasyon en fazla {TechnicalMaxHours:0} saat olabilir.");
        if (start <= now) return Invalid("Başlangıç saati geçmişte ya da şu an olamaz.");
        if (start > now.AddDays(horizonDays)) return Invalid($"En fazla {horizonDays} gün ilerisine rezervasyon yapılabilir.");
        return null;
    }

    private static RuleError Invalid(string message) => new(ApiErrorCodes.ReservationInvalidTime, message);

    public static ResourceLimits LimitsFor(ResourceKind kind, ReservationSettingsValues settings, decimal? machineMaxHours, int? machineMinGapHours) =>
        kind == ResourceKind.Well ? new ResourceLimits(settings.WaterMaxHours, settings.WaterMinGapHours) : new ResourceLimits(machineMaxHours, machineMinGapHours);

    public static bool ExceedsMaxHours(decimal hours, decimal? maxHours) => maxHours is { } m && hours > m;

    /// <summary>
    /// İki yönlü ara süresi: yeni aralık ile mevcut aralık arasındaki boşluk <paramref name="gapHours"/>'tan kısaysa (ya da aralıklar çakışıyorsa) ihlal.
    /// Mevcut aralık yeni aralıktan ÖNCE de SONRA da olabilir (ileri yöndeki mevcut rezervasyona karşı da denetlenir).
    /// </summary>
    public static bool ViolatesGap(DateTimeOffset start, DateTimeOffset end, DateTimeOffset otherStart, DateTimeOffset otherEnd, int gapHours) =>
        start < otherEnd.AddHours(gapHours) && otherStart < end.AddHours(gapHours);

    /// <summary>Ara süresi denetiminde sayılan durumlar (Beklemede/Onaylı/Tamamlandı); iptal, red, süresi düştü, kullanılmadı sayılmaz.</summary>
    public static bool CountsForGap(ReservationStatus status) => status is ReservationStatus.Pending or ReservationStatus.Approved or ReservationStatus.Completed;

    /// <summary>Başlama saatine kadar onaylanmamış bekleyen talep düşmüştür (işçi henüz işlemese de): saati tutmaz, onaylanamaz.</summary>
    public static bool IsStalePending(ReservationStatus status, DateTimeOffset startAt, DateTimeOffset now) => status == ReservationStatus.Pending && now >= startAt;

    /// <summary>Saati fiilen tutan kayıt mı (bekleyen ama süresi geçmiş olan tutmaz).</summary>
    public static bool HoldsSlotNow(ReservationStatus status, DateTimeOffset startAt, DateTimeOffset now) =>
        status == ReservationStatus.Approved || (status == ReservationStatus.Pending && !IsStalePending(status, startAt, now));

    /// <summary>Durum geçişleri (tek tablo): son durumlardan çıkış yoktur.</summary>
    public static bool CanTransition(ReservationStatus from, ReservationStatus to) => (from, to) switch
    {
        (ReservationStatus.Pending, ReservationStatus.Approved or ReservationStatus.Rejected or ReservationStatus.Cancelled or ReservationStatus.Expired) => true,
        (ReservationStatus.Approved, ReservationStatus.Completed or ReservationStatus.NotUsed or ReservationStatus.Cancelled) => true,
        (ReservationStatus.Completed, ReservationStatus.NotUsed) => true,
        _ => false,
    };

    /// <summary>
    /// "Kendi talebini onayladı": onaylayan talebi açan kişiyse YA DA talep onaylayanın kendi hanesine aitse (Avans ile aynı tanım).
    /// </summary>
    public static bool IsSelfApproval(Guid approverUserId, Guid requestedByUserId, Guid? approverHouseholdId, Guid requestHouseholdId) =>
        approverUserId == requestedByUserId || (approverHouseholdId is { } h && h == requestHouseholdId);

    /// <summary>
    /// İptal yetkisi. Çiftçi yolu (kendi hanesi, .Own izni): beklemedekini her zaman, onaylıyı başlangıca <paramref name="hoursBefore"/> saatten FAZLA varken gerekçesiz
    /// iptal eder. Talebi açan kişi beklemedeki talebini gerekçesiz iptal eder. Onay yetkisi olan çalışan beklemede/onaylıyı (tamamlanmadan) her zaman, gerekçeyle iptal eder.
    /// </summary>
    public static ReservationCancelDecision EvaluateCancel(
        ReservationStatus status, DateTimeOffset startAt, DateTimeOffset now, int hoursBefore,
        bool actorIsOwnHouseholdWithOwnPermission, bool actorIsRequester, bool actorCanApprove)
    {
        if (status is not (ReservationStatus.Pending or ReservationStatus.Approved)) return ReservationCancelDecision.InvalidState;
        var farmerTooLate = false;
        if (actorIsOwnHouseholdWithOwnPermission || (actorIsRequester && status == ReservationStatus.Pending))
        {
            if (status == ReservationStatus.Pending || startAt - now > TimeSpan.FromHours(hoursBefore)) return ReservationCancelDecision.Allowed;
            farmerTooLate = true;
        }
        if (actorCanApprove) return ReservationCancelDecision.AllowedAsStaff;
        return farmerTooLate ? ReservationCancelDecision.TooLate : ReservationCancelDecision.NotAllowed;
    }

    /// <summary>
    /// Gerçekleşen kullanım: rezervasyon başladıktan sonra girilir; yarım saat adımlı başlangıç, 0,5-24 saat süre; bitiş şimdiden sonra olamaz;
    /// gerçek başlangıç rezervasyon başlangıcından en çok 24 saat önce olabilir. Rezervasyonla (ya da başka rezervasyonla) çakışması engel DEĞİLDİR.
    /// </summary>
    public static RuleError? ValidateActual(DateTimeOffset reservationStart, DateTimeOffset actualStart, decimal hours, DateTimeOffset now)
    {
        if (now < reservationStart) return new(ApiErrorCodes.ReservationNotStarted, "Rezervasyon henüz başlamadı; kullanım saati girilemez.");
        if (!IsOnStep(actualStart)) return Usage("Gerçek başlangıç yarım saat adımıyla (örn. 14:00 ya da 14:30) girilmelidir.");
        if (hours < MinActualHours || hours > MaxActualHours || hours % 0.5m != 0m) return Usage("Kullanım süresi 0,5 ile 24 saat arasında, yarım saat adımıyla olmalı.");
        if (actualStart < reservationStart.AddHours(-ActualStartEarlySlackHours)) return Usage("Gerçek başlangıç, rezervasyon başlangıcından 24 saatten fazla önce olamaz.");
        if (actualStart > now) return Usage("Gerçek başlangıç gelecekte olamaz.");
        if (ActualEnd(actualStart, hours) > now) return Usage("Kullanımın bitişi gelecekte olamaz; iş bittikten sonra girilmelidir.");
        return null;
    }

    private static RuleError Usage(string message) => new(ApiErrorCodes.ReservationInvalidUsage, message);

    public static DateTimeOffset ActualEnd(DateTimeOffset actualStart, decimal hours) => actualStart.AddTicks((long)(hours * TimeSpan.TicksPerHour));

    /// <summary>"Kullanılmadı" yalnızca rezervasyon başladıktan sonra işaretlenir.</summary>
    public static bool CanMarkNotUsed(DateTimeOffset startAt, DateTimeOffset now) => now >= startAt;

    /// <summary>Su sınır ayarlarının geçerliliği (yönetim kurulu).</summary>
    public static string? ValidateSettings(decimal waterMaxHours, int waterMinGapHours, int horizonDays, int farmerCancelHoursBefore)
    {
        if (waterMaxHours < MinWaterMaxHours || waterMaxHours > TechnicalMaxHours || waterMaxHours % 0.5m != 0m) return "Su üst sınırı 1 ile 24 saat arasında, yarım saat adımıyla olmalı.";
        if (waterMinGapHours is < 0 or > 24 * 365) return "İki rezervasyon arası süre 0 ile 8760 saat arasında olmalı.";
        if (horizonDays is < 1 or > MaxHorizonDays) return "En fazla kaç gün ilerisine rezervasyon yapılacağı 1 ile 365 arasında olmalı.";
        if (farmerCancelHoursBefore is < 0 or > 720) return "Çiftçi iptal süresi 0 ile 720 saat arasında olmalı.";
        return null;
    }

    /// <summary>Makine sınırlarının geçerliliği (boş = sınır yok).</summary>
    public static string? ValidateMachineLimits(decimal? maxHours, int? minGapHours)
    {
        if (maxHours is { } m && (m < MinHours || m > TechnicalMaxHours || m % 0.5m != 0m)) return "Makine üst sınırı 1 ile 24 saat arasında, yarım saat adımıyla olmalı.";
        if (minGapHours is { } g && g is < 0 or > 24 * 365) return "Makine için iki iş arası süre 0 ile 8760 saat arasında olmalı.";
        return null;
    }
}

/// <summary>Rezervasyon bildirim metinleri (saf). Push metni türden üretilir (<c>PushText</c>) ve kişisel veri/saat taşımaz; bunlar uygulama içi ve SMS metnidir.</summary>
public static class ReservationNotificationText
{
    /// <summary>"12.01.2027 14:00-18:00" (aynı gün) ya da "12.01.2027 22:00 - 13.01.2027 02:00" (gece yarısını aşan), Türkiye saatiyle.</summary>
    public static string FormatRange(DateTimeOffset start, DateTimeOffset end)
    {
        var s = TurkeyTime.ToLocal(start);
        var e = TurkeyTime.ToLocal(end);
        return s.Date == e.Date ? $"{s:dd.MM.yyyy HH:mm}-{e:HH:mm}" : $"{s:dd.MM.yyyy HH:mm} - {e:dd.MM.yyyy HH:mm}";
    }

    /// <summary>Onay: SMS'te kaynak adı, tarih ve saat yazar; saat (ya da kaynak) talepten farklıysa eski ve yeni saat birlikte.</summary>
    public static (string Title, string Body, string Sms) Approved(string resourceName, DateTimeOffset start, DateTimeOffset end, DateTimeOffset requestedStart, DateTimeOffset requestedEnd, string? requestedResourceName)
    {
        var now = FormatRange(start, end);
        var changed = start != requestedStart || end != requestedEnd || requestedResourceName is not null;
        var was = requestedResourceName is not null ? $"{requestedResourceName}, {FormatRange(requestedStart, requestedEnd)}" : FormatRange(requestedStart, requestedEnd);
        return ("Rezervasyon onaylandı",
            changed ? $"Rezervasyonunuz onaylandı: {resourceName}, {now}. (Talep ettiğiniz: {was}; değiştirilerek onaylandı.)" : $"Rezervasyonunuz onaylandı: {resourceName}, {now}.",
            changed ? $"Multi-Koop: Rezervasyonunuz onaylandı: {resourceName}, {now} (talep: {was})." : $"Multi-Koop: Rezervasyonunuz onaylandı: {resourceName}, {now}.");
    }

    /// <summary>Red: gerekçe yalnızca uygulama içi metindedir; SMS'te yazmaz.</summary>
    public static (string Title, string Body, string Sms) Rejected(string resourceName, DateTimeOffset start, DateTimeOffset end, string reason) =>
        ("Rezervasyon reddedildi", $"{resourceName}, {FormatRange(start, end)} talebiniz reddedildi. Gerekçe: {reason}",
         $"Multi-Koop: {resourceName}, {FormatRange(start, end)} rezervasyon talebiniz reddedildi. Ayrıntı için kooperatifi arayın.");

    /// <summary>Personel iptali: gerekçe yalnızca uygulama içi metindedir.</summary>
    public static (string Title, string Body, string Sms) CancelledByStaff(string resourceName, DateTimeOffset start, DateTimeOffset end, string? reason) =>
        ("Rezervasyon iptal edildi", $"{resourceName}, {FormatRange(start, end)} rezervasyonunuz kooperatif tarafından iptal edildi." + (string.IsNullOrWhiteSpace(reason) ? "" : $" Gerekçe: {reason}"),
         $"Multi-Koop: {resourceName}, {FormatRange(start, end)} rezervasyonunuz kooperatif tarafından iptal edildi.");

    public static (string Title, string Body, string Sms) Expired(string resourceName, DateTimeOffset start, DateTimeOffset end) =>
        ("Rezervasyon talebi düştü", $"{resourceName}, {FormatRange(start, end)} talebiniz başlama saatine kadar onaylanmadığı için düştü. Gerekirse yeniden talep edebilirsiniz.",
         $"Multi-Koop: {resourceName}, {FormatRange(start, end)} rezervasyon talebiniz onaylanmadığı için düştü.");

    /// <summary>Atanan operatöre (uygulama içi; kişisel veri yok: hane adı yazılmaz).</summary>
    public static (string Title, string Body) OperatorAssigned(string resourceName, DateTimeOffset start, DateTimeOffset end) =>
        ("Yeni iş atandı", $"{resourceName} için {FormatRange(start, end)} işi size atandı.");

    public static (string Title, string Body) OperatorReleased(string resourceName, DateTimeOffset start, DateTimeOffset end) =>
        ("İş ataması kaldırıldı", $"{resourceName} için {FormatRange(start, end)} işi artık size ait değil.");
}
