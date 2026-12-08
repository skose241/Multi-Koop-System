using System.Security.Cryptography;

namespace MultiKoop.Api.Modules.Auth.Policies;

public enum OtpOutcome { Ok, Wrong, Expired, TooManyAttempts, Unusable }

/// <summary>OTP üretimi ve doğrulama kuralı (saf; DB'den bağımsız).</summary>
public static class OtpPolicy
{
    public const int Digits = 6;

    /// <summary>Kriptografik rastgele 6 haneli kod (başında sıfır olabilir).</summary>
    public static string Generate() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", global::System.Globalization.CultureInfo.InvariantCulture);

    public static bool IsWellFormed(string? code) => code is { Length: Digits } && code.All(char.IsAsciiDigit);

    /// <summary>
    /// Kodun kullanılabilirliği (iptal/tüketilmiş değil, süresi dolmamış, deneme hakkı var) ve eşleşme sonucu.
    /// Sıra önemlidir: süresi dolmuş/deneme hakkı bitmiş koda doğru kod girilse de kabul edilmez.
    /// </summary>
    public static OtpOutcome Evaluate(DateTimeOffset now, DateTimeOffset expiresAt, int failedAttempts, int maxAttempts, bool consumedOrInvalidated, bool matches)
    {
        if (consumedOrInvalidated) return OtpOutcome.Unusable;
        if (now >= expiresAt) return OtpOutcome.Expired;
        if (failedAttempts >= maxAttempts) return OtpOutcome.TooManyAttempts;
        return matches ? OtpOutcome.Ok : OtpOutcome.Wrong;
    }
}
