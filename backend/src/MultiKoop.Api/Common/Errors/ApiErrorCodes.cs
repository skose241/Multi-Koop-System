namespace MultiKoop.Api.Common.Errors;

/// <summary>Makine tarafından okunabilir hata kodları (ProblemDetails "code" alanı). Tek yerde tutulur.</summary>
public static class ApiErrorCodes
{
    public const string ValidationFailed = "validation_failed";
    public const string NotFound = "not_found";
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";
    public const string Conflict = "conflict";
    public const string BadRequest = "bad_request";
    public const string MethodNotAllowed = "method_not_allowed";
    /// <summary>Kilit (TC+IP / TC geniş) ya da kota nedeniyle geçici ret; kayıtlı/kayıtsız TC için aynıdır.</summary>
    public const string TooManyAttempts = "too_many_attempts";
    /// <summary>Genel istek hızı sınırı (IP başına).</summary>
    public const string TooManyRequests = "too_many_requests";
    /// <summary>OTP kodu hatalı, süresi dolmuş, kullanılmış ya da eşleşen kayıt yok (hepsi için aynı yanıt).</summary>
    public const string InvalidOtp = "invalid_otp";
    public const string InternalError = "internal_error";
}
