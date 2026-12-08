namespace MultiKoop.Api.Modules.Auth.Policies;

/// <summary>Kilit eşikleri (CLAUDE.md "Kimlik Doğrulama"; ayardan gelir).</summary>
public sealed class LockOptions
{
    /// <summary>TC+IP: bu kadar yanlış denemede o IP için kilit.</summary>
    public int IpPairMaxFailures { get; set; } = 5;
    public int IpPairWindowMinutes { get; set; } = 15;
    public int IpPairLockMinutes { get; set; } = 15;

    /// <summary>TC başına geniş sınır: pencerede bu kadar yanlış denemede TC kilidi.</summary>
    public int TcWideMaxFailures { get; set; } = 30;
    public int TcWideWindowMinutes { get; set; } = 60;
    public int TcWideLockMinutes { get; set; } = 60;

    /// <summary>Zaman penceresi (<see cref="WideLockCountWindowHours"/>) içinde bu kadar geniş kilit dolarsa PIN geçersiz olur (hesap sahibi etkin değilse).</summary>
    public int WideLocksToInvalidatePin { get; set; } = 3;
    /// <summary>"Art arda geniş kilit" sayımının zaman penceresi (saat). "Son başarılı girişten beri" ölçütü kullanılmaz (refresh ile oturum süren kullanıcıda birikirdi).</summary>
    public int WideLockCountWindowHours { get; set; } = 24;
    /// <summary>
    /// Hesap sahibinin tanınan cihazından son bu kadar günde başarılı giriş/yenileme varsa PIN geçersizleştirme UYGULANMAZ
    /// (yalnızca TC bilen birinin sahibi PIN'siz bırakmasını önler; TC kilidi yine uygulanır, tanınan cihaz zaten kilitten muaftır).
    /// </summary>
    public int OwnerActiveDays { get; set; } = 30;

    /// <summary>OTP doğrulamada TC+IP başına yanlış kod sınırı (pencerede bu kadar yanlışta o IP için OTP doğrulama kilidi).</summary>
    public int OtpIpMaxFailures { get; set; } = 5;
    public int OtpIpWindowMinutes { get; set; } = 15;
    public int OtpIpLockMinutes { get; set; } = 15;

    /// <summary>Tanınan cihaz güvenlik ağı: art arda bu kadar yanlış PIN'de cihaz tanınmazlığa düşer.</summary>
    public int RecognizedDeviceMaxFailures { get; set; } = 10;

    /// <summary>Tanınmayan cihaz uyarısı en sık bu aralıkla (dakika).</summary>
    public int AlertIntervalMinutes { get; set; } = 60;
}

/// <summary>Kilit kararları (saf hesaplayıcılar; sayımlar dışarıdan verilir).</summary>
public static class LockPolicy
{
    public static bool IpPairShouldLock(LockOptions o, int failuresInWindow) => failuresInWindow >= o.IpPairMaxFailures;
    public static bool TcWideShouldLock(LockOptions o, int failuresInWindow) => failuresInWindow >= o.TcWideMaxFailures;
    public static bool OtpIpShouldLock(LockOptions o, int failuresInWindow) => failuresInWindow >= o.OtpIpMaxFailures;

    /// <summary>
    /// PIN geçersizleşir: pencere içindeki geniş kilit sayısı eşiğe ulaştı VE hesap sahibi son <see cref="LockOptions.OwnerActiveDays"/> günde
    /// tanınan cihazından başarılı giriş/yenileme yapmadı.
    /// </summary>
    public static bool ShouldInvalidatePin(LockOptions o, int wideLocksInWindow, bool ownerRecentlyActive) =>
        !ownerRecentlyActive && wideLocksInWindow >= o.WideLocksToInvalidatePin;
    public static bool DeviceShouldBeDemoted(LockOptions o, int consecutiveDeviceFailures) => consecutiveDeviceFailures >= o.RecognizedDeviceMaxFailures;

    /// <summary>Uyarı gönderilmeli mi: son uyarıdan bu yana yeterli süre geçtiyse (ya da hiç uyarı yoksa).</summary>
    public static bool ShouldAlert(LockOptions o, DateTimeOffset now, DateTimeOffset? lastAlertAt) =>
        lastAlertAt is null || now - lastAlertAt.Value >= TimeSpan.FromMinutes(o.AlertIntervalMinutes);

    /// <summary>
    /// Kilit uygulanır mı: yalnızca TANINMAYAN cihazlara. Tanınan cihaz (kilit sırasında bile) kilitlenmez.
    /// </summary>
    public static bool LocksApplyTo(bool deviceRecognized) => !deviceRecognized;
}

/// <summary>
/// Cihaz tanıma kuralı (saf). Tanınan cihaz = kullanıcıya bağlı, iptal edilmememiş ve tanıma süresi (geçerli refresh zinciri
/// ömrü kadar) içinde başarılı oturum faaliyeti (giriş/yenileme) görmüş cihaz.
/// </summary>
public static class DeviceRecognition
{
    public static bool IsRecognized(Guid? deviceUserId, Guid? candidateUserId, DateTimeOffset? revokedAt, DateTimeOffset lastSeenAt, DateTimeOffset now, TimeSpan recognitionPeriod) =>
        deviceUserId is not null && candidateUserId is not null && deviceUserId == candidateUserId
        && revokedAt is null && now - lastSeenAt <= recognitionPeriod;
}
