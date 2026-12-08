namespace MultiKoop.Api.Common.Errors;

/// <summary>İş kuralı hatası: kod, HTTP durumu ve kullanıcıya dönecek (Türkçe) mesajla fırlatılır.</summary>
public class ApiException(string code, string message, int statusCode = StatusCodes.Status400BadRequest)
    : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;

    /// <summary>Hata yanıtına eklenen ek alanlar (örn. <c>existingRecord</c>); yalnızca kişisel olmayan, çağıranın görmeye yetkili olduğu bilgi.</summary>
    public IReadOnlyDictionary<string, object?>? Extensions { get; init; }
}

/// <summary>Doğrulama hatası; alan adı (camelCase) -> mesajlar.</summary>
public sealed class RequestValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("Doğrulama hatası.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

internal static class ErrorNames
{
    public static string ToCamelCase(string name) =>
        string.IsNullOrEmpty(name) ? name : string.Join('.', name.Split('.').Select(Lower));

    private static string Lower(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
}

/// <summary>İşaretleyici: bu hata audit'e "başarısız işlem" kaydı yazmaz (anonim uçlarda tekrarlayan reddin audit'i şişirmesini önler).</summary>
public interface ISuppressFailureAudit;
