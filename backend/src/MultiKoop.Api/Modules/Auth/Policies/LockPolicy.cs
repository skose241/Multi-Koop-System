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

    /// <summary>Başarılı giriş olmadan bu kadar geniş kilit dolarsa PIN geçersiz olur.</summary>
    public int WideLocksToInvalidatePin { get; set; } = 3;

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
    public static bool ShouldInvalidatePin(LockOptions o, int wideLocksSinceLastSuccess) => wideLocksSinceLastSuccess >= o.WideLocksToInvalidatePin;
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
