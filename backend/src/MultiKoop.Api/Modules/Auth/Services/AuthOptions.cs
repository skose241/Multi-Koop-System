using MultiKoop.Api.Modules.Auth.Policies;

namespace MultiKoop.Api.Modules.Auth.Services;

/// <summary><c>Auth</c> yapılandırma bölümü. Değerler ayarlanabilir; varsayılanlar CLAUDE.md ile uyumludur.</summary>
public sealed class AuthOptions
{
    public const string Section = "Auth";

    public OtpOptions Otp { get; set; } = new();
    public LockOptions Lock { get; set; } = new();
    public RefreshOptions Refresh { get; set; } = new();
    public WorkerOptions Worker { get; set; } = new();
    public RateLimitOptions RateLimit { get; set; } = new();
    public RetentionOptions Retention { get; set; } = new();

    /// <summary>Çerez modunda (web) Origin başlığı bu listede ya da isteğin kendi kaynağında olmalı (Development'ta Vite).</summary>
    public string[] AllowedOrigins { get; set; } = [];
}

public sealed class OtpOptions
{
    public int ValidMinutes { get; set; } = 5;
    /// <summary>
    /// Bir koda toplam (TÜM IP'lerden) yanlış deneme üst sınırı; dolunca kod yanar. Bilerek yüksektir: asıl sınır TC+IP başınadır
    /// (<see cref="LockOptions.OtpIpMaxFailures"/>), böylece başka bir IP'den gelen birkaç yanlış deneme kurbanın kodunu yakamaz;
    /// bu üst sınır yalnızca dağıtık kaba kuvveti sınırlar (50 deneme / 1.000.000 olasılık = 0,005%).
    /// </summary>
    public int MaxWrongAttemptsPerCode { get; set; } = 50;
    /// <summary>Aynı kişiye iki OTP SMS'i arasındaki en az süre.</summary>
    public int ResendCooldownSeconds { get; set; } = 60;
    /// <summary>24 saatte GERÇEKTEN gönderilen OTP SMS sayısı sınırı (kişi / telefon başına).</summary>
    public int MaxPerPersonPerDay { get; set; } = 5;
    public int MaxPerPhonePerDay { get; set; } = 5;
    /// <summary>Uyarı SMS'leri (hane SMS tercihliyse) için ayrı günlük sınır.</summary>
    public int MaxAlertSmsPerPersonPerDay { get; set; } = 1;
    /// <summary>İş bildirimi SMS'leri (avans onay/red/süre dolumu; hane SMS tercihliyse) için ayrı günlük sınır: 24 saatte GERÇEKTEN gönderilen + sıradaki. Dolunca bildirim uygulama içine düşer.</summary>
    public int MaxNoticeSmsPerPersonPerDay { get; set; } = 5;
    /// <summary>
    /// Kuyruğu şişirmeye karşı gevşek IP sınırı: aynı IP'den saatte kuyruğa alınacak en çok OTP isteği (yanıt değişmez). Ofis/operatör ortak IP'si
    /// (CGNAT) arkasındaki çok sayıda köylüyü engellememesi için yüksektir; asıl sınır kişi (TC + telefon) bazındadır.
    /// </summary>
    public int MaxQueuedPerIpPerHour { get; set; } = 200;
    /// <summary>Asıl sınır: aynı TC + telefon çifti için saatte kuyruğa alınacak en çok OTP isteği (yanıt değişmez).</summary>
    public int MaxQueuedPerPersonPerHour { get; set; } = 10;
}

public sealed class RefreshOptions
{
    public int SlidingDays { get; set; } = 30;
    public int AbsoluteDays { get; set; } = 90;
    /// <summary>Cihaz tanıma süresi (son başarılı faaliyetten itibaren).</summary>
    public int DeviceRecognitionDays { get; set; } = 90;
    /// <summary>
    /// Rotasyonla kullanılmış bir yenileme belirteci bu süre (sn) içinde yeniden gelirse ÇALINMA sayılmaz (eşzamanlı yenileme, zayıf ağda yeniden deneme,
    /// çift sekme): aynı zincirde eşdeğer geçerli yeni belirteç verilir. Süre dışında, yerine verilen belirteç hiç kullanılmadıysa (yanıt ulaşmamış) o iptal edilip
    /// yenisi verilir; kullanıldıysa çalınmadır.
    /// </summary>
    public int ReuseToleranceSeconds { get; set; } = 30;
    /// <summary>Tolerans içinde bir belirteç için verilebilecek en çok kardeş yenileme; aşılınca süre dışı kuralı uygulanır.</summary>
    public int MaxReplaysInTolerance { get; set; } = 3;
    /// <summary>
    /// "Yanıt ulaşmamış" kabulünün üst sınırı (gün, belirtecin ilk kullanımından itibaren). Bu süreden sonra gelen eski belirteç çalınma sayılmadan
    /// reddedilir (uyarı gitmez, cihaz tanınmaya devam eder); kişi PIN ile yeniden girer.
    /// </summary>
    public int LostResponseMaxDays { get; set; } = 7;
}

public sealed class WorkerOptions
{
    public bool Enabled { get; set; } = true;
    public int PollSeconds { get; set; } = 1;
    /// <summary>Bir işin en çok kaç kez denendiği; sonra "başarısız" işaretlenir ve kuyruk onu bir daha almaz.</summary>
    public int MaxAttempts { get; set; } = 5;
    /// <summary>Hatalı işin yeniden denenmeden önceki bekleme süresi (deneme sayısıyla çarpılır).</summary>
    public int RetryBackoffSeconds { get; set; } = 30;
}

/// <summary>Eski kayıtların periyodik temizliği (audit tablosuna dokunulmaz; değiştirilemez).</summary>
public sealed class RetentionOptions
{
    /// <summary>İptal edilmiş cihaz kaydı bu kadar gün sonra silinir; ayrıca tanıma süresi + bu kadar gün hareketsiz cihazlar silinir.</summary>
    public int TrustedDeviceDays { get; set; } = 30;
    public int LockDays { get; set; } = 7;
    public int ReadNotificationDays { get; set; } = 90;
    public int AnyNotificationDays { get; set; } = 180;
}

public sealed class RateLimitOptions
{
    /// <summary>/api/auth/* için IP başına dakikalık istek sınırı (kaba DoS koruması; kilit kurallarından ayrı).</summary>
    public int PerMinute { get; set; } = 60;
    /// <summary>
    /// /api/auth/* için AYNI ANDA işlenen en çok istek. Her giriş isteği audit transaction'ı + kilit yazımı için bağlantı tutar (en çok 2);
    /// bu sınır, Npgsql havuz boyutunun (varsayılan 100) YARISINDAN az olmalıdır (havuz boyutunu değiştirirseniz bunu da ayarlayın).
    /// </summary>
    public int MaxConcurrent { get; set; } = 32;
    /// <summary>Eşzamanlılık sınırı dolunca bekletilen istek sayısı; bunun ötesi 429 (<c>too_many_requests</c>).</summary>
    public int QueueLimit { get; set; } = 100;
}
