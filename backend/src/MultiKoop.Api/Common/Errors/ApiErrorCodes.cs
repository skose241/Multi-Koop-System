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
    public const string InternalError = "internal_error";
}
