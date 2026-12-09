using System.Security.Cryptography;
using MultiKoop.Api.Common.Errors;

namespace MultiKoop.Api.Common.Excel;

/// <summary>
/// Önizleme ↔ uygulama sözleşmesi: önizleme dosyanın SHA-256 özetini (küçük harf onaltılık) döner, uygulama aynı özeti ister.
/// Kullanıcı önizlemede gördüğünden farklı bir dosya gönderirse uygulama 409 ile reddedilir (görülen = yazılan).
/// </summary>
public static class ImportFileHash
{
    public static string Compute(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    public static void EnsureMatches(string? expected, byte[] content)
    {
        if (string.IsNullOrWhiteSpace(expected))
            throw new RequestValidationException(new Dictionary<string, string[]> { ["expectedSha256"] = ["Önizlemedeki dosya özeti (expectedSha256) gerekli."] });
        var actual = Compute(content);
        // Sabit zamanlı karşılaştırma gerekmez (gizli değil); büyük/küçük harf farkı tolere edilir.
        if (!string.Equals(expected.Trim(), actual, StringComparison.OrdinalIgnoreCase))
            throw new ApiException(ApiErrorCodes.Conflict,
                "Gönderilen dosya, önizlemede incelenen dosyadan farklı. Dosyayı yeniden önizleyip onaylayın.", StatusCodes.Status409Conflict);
    }
}
