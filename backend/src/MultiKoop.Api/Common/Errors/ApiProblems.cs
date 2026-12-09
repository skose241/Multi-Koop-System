using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace MultiKoop.Api.Common.Errors;

/// <summary>İstisnaları tutarlı ProblemDetails yanıtına çevirir. Her yanıtta "code" alanı bulunur.</summary>
public static class ApiProblems
{
    public const string CodeKey = "code";

    public static ProblemDetails FromException(Exception exception) => exception switch
    {
        RequestValidationException v => new ValidationProblemDetails(v.Errors.ToDictionary(e => e.Key, e => e.Value))
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Doğrulama hatası",
            Detail = "Bir veya daha fazla alan geçersiz.",
            Extensions = { [CodeKey] = ApiErrorCodes.ValidationFailed },
        },
        ApiException a => WithExtensions(Create(a.StatusCode, a.Code, a.Message), a.Extensions),
        // Eşzamanlı isteklerde tekillik kısıtı ihlali: 500 değil 409 (genel mesaj; kişisel veri yok).
        _ when DatabaseErrors.ToConflict(exception) is { } c => Create(c.StatusCode, c.Code, c.Message),
        // Beklenmeyen hatada ayrıntı sızdırılmaz.
        _ => Create(StatusCodes.Status500InternalServerError, ApiErrorCodes.InternalError,
            "Beklenmeyen bir hata oluştu. Lütfen daha sonra tekrar deneyin."),
    };

    public static string CodeForStatus(int status) => status switch
    {
        StatusCodes.Status400BadRequest => ApiErrorCodes.BadRequest,
        StatusCodes.Status401Unauthorized => ApiErrorCodes.Unauthorized,
        StatusCodes.Status403Forbidden => ApiErrorCodes.Forbidden,
        StatusCodes.Status404NotFound => ApiErrorCodes.NotFound,
        StatusCodes.Status405MethodNotAllowed => ApiErrorCodes.MethodNotAllowed,
        StatusCodes.Status409Conflict => ApiErrorCodes.Conflict,
        StatusCodes.Status429TooManyRequests => ApiErrorCodes.TooManyRequests,
        _ => ApiErrorCodes.InternalError,
    };

    public static string TitleForStatus(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "Geçersiz istek",
        StatusCodes.Status401Unauthorized => "Kimlik doğrulaması gerekli",
        StatusCodes.Status403Forbidden => "Bu işlem için yetkiniz yok",
        StatusCodes.Status404NotFound => "Kayıt bulunamadı",
        StatusCodes.Status405MethodNotAllowed => "Yöntem desteklenmiyor",
        StatusCodes.Status409Conflict => "Çakışma",
        StatusCodes.Status429TooManyRequests => "Çok fazla deneme",
        StatusCodes.Status503ServiceUnavailable => "Hizmet şu an kullanılamıyor",
        _ => "Beklenmeyen bir hata oluştu",
    };

    private static ProblemDetails WithExtensions(ProblemDetails problem, IReadOnlyDictionary<string, object?>? extensions)
    {
        if (extensions is not null)
            foreach (var (key, value) in extensions) problem.Extensions[key] = value;
        return problem;
    }

    private static ProblemDetails Create(int status, string code, string detail) => new()
    {
        Status = status,
        Title = TitleForStatus(status),
        Detail = detail,
        Extensions = { [CodeKey] = code },
    };
}

public sealed class ApiExceptionHandler(IProblemDetailsService problemDetailsService, ILogger<ApiExceptionHandler> logger)
    : IExceptionHandler
{
    public const int StatusCodeClientClosedRequest = 499;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // İstemci bağlantıyı kapattı: hata değil; log yazılmaz, 500 üretilmez (yanıtı okuyan kimse yok).
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            if (!httpContext.Response.HasStarted)
                httpContext.Response.StatusCode = StatusCodeClientClosedRequest;
            return true;
        }

        if (DatabaseErrors.IsUniqueViolation(exception))
            logger.LogWarning("Tekillik kısıtı ihlali (409): {Path} kısıt={Constraint}", httpContext.Request.Path.Value, DatabaseErrors.ConstraintOf(exception));
        else if (DatabaseErrors.FindTriggerError(exception) is { } trig)
            logger.LogWarning("Veritabanı kuralı reddi: {Path} kod={SqlState}", httpContext.Request.Path.Value, trig.SqlState);
        else if (exception is not (RequestValidationException or ApiException))
            logger.LogError(exception, "Beklenmeyen hata: {Path}", httpContext.Request.Path.Value);

        var problem = ApiProblems.FromException(exception);
        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }
}

public static class ApiErrorsServiceCollectionExtensions
{
    public static IServiceCollection AddApiErrors(this IServiceCollection services)
    {
        services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
        {
            // Varsayılan (404 vb.) yanıtlara da tutarlı kod ve Türkçe başlık ekle.
            var pd = ctx.ProblemDetails;
            var status = pd.Status ?? ctx.HttpContext.Response.StatusCode;
            if (!pd.Extensions.ContainsKey(ApiProblems.CodeKey))
            {
                pd.Extensions[ApiProblems.CodeKey] = ApiProblems.CodeForStatus(status);
                pd.Title = ApiProblems.TitleForStatus(status);
            }
        });
        services.AddExceptionHandler<ApiExceptionHandler>();
        return services;
    }
}
