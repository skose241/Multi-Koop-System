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

    /// <summary>Çerez modunda (web) Origin başlığı bu listede ya da isteğin kendi kaynağında olmalı (Development'ta Vite).</summary>
    public string[] AllowedOrigins { get; set; } = [];
}

public sealed class OtpOptions
{
    public int ValidMinutes { get; set; } = 5;
    public int MaxWrongAttempts { get; set; } = 5;
    /// <summary>Aynı kişiye iki OTP SMS'i arasındaki en az süre.</summary>
    public int ResendCooldownSeconds { get; set; } = 60;
    /// <summary>24 saatte GERÇEKTEN gönderilen OTP SMS sayısı sınırı (kişi / telefon başına).</summary>
    public int MaxPerPersonPerDay { get; set; } = 5;
    public int MaxPerPhonePerDay { get; set; } = 5;
    /// <summary>Uyarı SMS'leri (hane SMS tercihliyse) için ayrı günlük sınır.</summary>
    public int MaxAlertSmsPerPersonPerDay { get; set; } = 3;
    /// <summary>Kuyruğu şişirmeye karşı: aynı IP'den saatte kuyruğa alınacak en çok OTP isteği (yanıt değişmez).</summary>
    public int MaxQueuedPerIpPerHour { get; set; } = 20;
}

public sealed class RefreshOptions
{
    public int SlidingDays { get; set; } = 30;
    public int AbsoluteDays { get; set; } = 90;
    /// <summary>Cihaz tanıma süresi (son başarılı faaliyetten itibaren).</summary>
    public int DeviceRecognitionDays { get; set; } = 90;
}

public sealed class WorkerOptions
{
    public bool Enabled { get; set; } = true;
    public int PollSeconds { get; set; } = 1;
}

public sealed class RateLimitOptions
{
    /// <summary>/api/auth/* için IP başına dakikalık istek sınırı (kaba DoS koruması; kilit kurallarından ayrı).</summary>
    public int PerMinute { get; set; } = 60;
}
