using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Common.Sms;
using MultiKoop.Api.Modules.Auth.Features;
using MultiKoop.Api.Modules.Auth.Services;

namespace MultiKoop.Api.Modules.Auth;

public sealed record RequestOtpRequest(string NationalId, string Phone);
public sealed record SetPinRequest(string NationalId, string Code, string NewPin);
public sealed record LoginRequest(string NationalId, string Pin, string? DeviceToken);
public sealed record RefreshRequest(string? RefreshToken);
public sealed record LogoutRequest(string? RefreshToken);
public sealed record ChangePinRequest(string CurrentPin, string NewPin, string? DeviceToken);

/// <summary>
/// Çerez modu (web): istek <c>X-Auth-Mode: cookie</c> başlığı taşırsa refresh ve cihaz belirteçleri JSON gövdesinde DÖNMEZ;
/// <c>HttpOnly; Secure; SameSite=Strict; Path=/api/auth</c> çerezleriyle taşınır. Mobil istemci başlığı göndermez, belirteçleri gövdede alır.
/// CSRF: (1) SameSite=Strict (çapraz site isteğe çerez eklenmez), (2) çerez modu özel başlık ister: tarayıcı çapraz kaynaktan özel başlığı
/// yalnızca CORS ön-uçuşuyla gönderebilir ve Production'da CORS kapalıdır, (3) Origin başlığı varsa isteğin kendi kaynağı ya da
/// <c>Auth:AllowedOrigins</c> ile eşleşmeli, (4) Sec-Fetch-Site: cross-site reddedilir. Çerezler yalnızca /api/auth yoluna gider ve JS okuyamaz (XSS ile çalınamaz);
/// erişim belirteci bellekte tutulur.
/// </summary>
internal static class AuthHttp
{
    public const string ModeHeader = "X-Auth-Mode";
    public const string RefreshCookie = "mk_refresh";
    public const string DeviceCookie = "mk_device";
    public const string CookiePath = "/api/auth";

    public static bool IsCookieMode(HttpRequest r) => string.Equals(r.Headers[ModeHeader], "cookie", StringComparison.OrdinalIgnoreCase);

    public static void EnsureSameOrigin(HttpContext http, AuthOptions options)
    {
        var req = http.Request;
        if (string.Equals(req.Headers["Sec-Fetch-Site"], "cross-site", StringComparison.OrdinalIgnoreCase)) throw CsrfRejected();
        var origin = req.Headers.Origin.ToString();
        if (origin.Length == 0) return; // aynı kaynaktan GET/özel istemci; yine de çerez SameSite=Strict ile korunur
        var own = $"{req.Scheme}://{req.Host}";
        if (!string.Equals(origin, own, StringComparison.OrdinalIgnoreCase)
            && !options.AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase)) throw CsrfRejected();
    }

    private static ApiException CsrfRejected() => new(ApiErrorCodes.Forbidden, "İstek kaynağı kabul edilmedi.", StatusCodes.Status403Forbidden);

    public static string? RefreshFrom(HttpContext http, string? body) =>
        !string.IsNullOrWhiteSpace(body) ? body : IsCookieMode(http.Request) ? http.Request.Cookies[RefreshCookie] : null;

    public static string? DeviceFrom(HttpContext http, string? body) =>
        !string.IsNullOrWhiteSpace(body) ? body : IsCookieMode(http.Request) ? http.Request.Cookies[DeviceCookie] : null;

    /// <summary>Çerez modunda belirteçleri çereze yazar ve gövdeden çıkarır.</summary>
    public static AuthTokensDto Deliver(HttpContext http, AuthTokensDto tokens)
    {
        if (!IsCookieMode(http.Request)) return tokens;
        http.Response.Cookies.Append(RefreshCookie, tokens.RefreshToken!, Options(tokens.RefreshTokenExpiresAt));
        if (tokens.DeviceToken is not null)
            http.Response.Cookies.Append(DeviceCookie, tokens.DeviceToken, Options(DateTimeOffset.UtcNow.AddDays(400)));
        return tokens with { RefreshToken = null, DeviceToken = null };
    }

    public static void ClearCookies(HttpContext http)
    {
        http.Response.Cookies.Delete(RefreshCookie, new CookieOptions { Path = CookiePath, Secure = true, SameSite = SameSiteMode.Strict, HttpOnly = true });
        http.Response.Cookies.Delete(DeviceCookie, new CookieOptions { Path = CookiePath, Secure = true, SameSite = SameSiteMode.Strict, HttpOnly = true });
    }

    private static CookieOptions Options(DateTimeOffset expires) => new()
    {
        HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = CookiePath, Expires = expires, IsEssential = true,
    };
}

public static class AuthModule
{
    public const string RateLimitPolicy = "auth";

    public static IServiceCollection AddAuthModule(this IServiceCollection services, IConfiguration configuration, IHostEnvironment env)
    {
        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.Section));
        services.AddScoped<IClientIp, ClientIp>();
        services.AddSingleton<IPinHasher, PinHasher>();
        services.AddScoped<SessionService>();
        services.AddSingleton<ILoginGuard, LoginGuard>();
        services.AddSingleton<ISessionTheftHandler, SessionTheftHandler>();
        services.AddScoped<IAuthJobProcessor, AuthJobProcessor>();
        services.AddHostedService<AuthBackgroundWorker>();
        // SMS: yalnızca sahte gönderici var (gerçek sağlayıcı Faz 9). Development/Testing dışında açılış StartupGuards ile durur.
        services.AddSingleton<ISmsSender, ConsoleSmsSender>();

        var rl = configuration.GetSection("Auth:RateLimit").Get<RateLimitOptions>() ?? new RateLimitOptions();
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // Bağlantı havuzu koruması: /api/auth/* aynı anda en çok MaxConcurrent istek işler (her istek audit transaction'ı + kilit yazımı için
            // bağlantı tutar); fazlası kuyrukta bekler, kuyruk da dolarsa 429. Sınır havuz boyutunun yarısından azdır (Auth:RateLimit:MaxConcurrent).
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                http.Request.Path.StartsWithSegments("/api/auth")
                    ? RateLimitPartition.GetConcurrencyLimiter("auth-concurrency", _ => new ConcurrencyLimiterOptions
                    {
                        PermitLimit = Math.Max(1, rl.MaxConcurrent), QueueLimit = Math.Max(0, rl.QueueLimit),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    })
                    : RateLimitPartition.GetNoLimiter("none"));
            o.AddPolicy(RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                ClientIp.Normalize(http.Connection.RemoteIpAddress),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = rl.PerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.OnRejected = async (ctx, ct) =>
            {
                ctx.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                var problems = ctx.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problems.TryWriteAsync(new ProblemDetailsContext
                {
                    HttpContext = ctx.HttpContext,
                    ProblemDetails = new Microsoft.AspNetCore.Mvc.ProblemDetails
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = ApiProblems.TitleForStatus(StatusCodes.Status429TooManyRequests),
                        Detail = "Çok fazla istek gönderdiniz. Lütfen biraz bekleyin.",
                        Extensions = { [ApiProblems.CodeKey] = ApiErrorCodes.TooManyRequests },
                    },
                });
            };
        });
        return services;
    }

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        // Anonim uçlar: yetkilendirme yok; her ucun komutu [AnonymousAccess] ile bilinçli işaretlidir.
        var g = app.MapGroup("/api/auth").WithTags("Giriş").RequireRateLimiting(RateLimitPolicy);

        g.MapPost("otp/request", (IDispatcher d, RequestOtpRequest r, CancellationToken ct) => d.Send(new RequestOtpCommand(r.NationalId, r.Phone), ct))
            .WithName("RequestOtp").WithSummary("İlk giriş / PIN'imi unuttum: TC + telefon eşleşirse telefona 6 haneli kod gönderilir. Yanıt HER durumda aynıdır.")
            .Produces<OtpRequestAcceptedDto>();

        g.MapPost("otp/verify", async (IDispatcher d, HttpContext http, IOptions<AuthOptions> o, SetPinRequest r, CancellationToken ct) =>
            {
                Guard(http, o.Value);
                return AuthHttp.Deliver(http, await d.Send(new SetPinWithOtpCommand(r.NationalId, r.Code, r.NewPin), ct));
            })
            .WithName("VerifyOtpAndSetPin").WithSummary("Kod + yeni PIN: PIN kaydedilir, hesap aktif olur, giriş yapılmış sayılır. Çerez modu: X-Auth-Mode: cookie.")
            .Produces<AuthTokensDto>();

        g.MapPost("login", async (IDispatcher d, HttpContext http, IOptions<AuthOptions> o, LoginRequest r, CancellationToken ct) =>
            {
                Guard(http, o.Value);
                return AuthHttp.Deliver(http, await d.Send(new LoginCommand(r.NationalId, r.Pin, AuthHttp.DeviceFrom(http, r.DeviceToken)), ct));
            })
            .WithName("Login").WithSummary("TC + PIN ile giriş. Erişim belirteci (15 dk) + yenileme belirteci + (yeni cihazda) cihaz belirteci. Çerez modu: X-Auth-Mode: cookie.")
            .Produces<AuthTokensDto>();

        g.MapPost("refresh", async (IDispatcher d, HttpContext http, IOptions<AuthOptions> o, RefreshRequest? r, CancellationToken ct) =>
            {
                Guard(http, o.Value);
                var token = AuthHttp.RefreshFrom(http, r?.RefreshToken) ?? throw AuthErrorsPublic.InvalidSession();
                return AuthHttp.Deliver(http, await d.Send(new RefreshTokenCommand(token), ct));
            })
            .WithName("RefreshToken").WithSummary("Yenileme belirteciyle yeni belirteç çifti (rotasyon; kullanılmış belirteç tekrar gelirse zincir iptal edilir). Çerez modunda belirteç çerezden okunur.")
            .Produces<AuthTokensDto>();

        g.MapPost("logout", async (IDispatcher d, HttpContext http, IOptions<AuthOptions> o, LogoutRequest? r, CancellationToken ct) =>
            {
                Guard(http, o.Value);
                await d.Send(new LogoutCommand(AuthHttp.RefreshFrom(http, r?.RefreshToken)), ct);
                AuthHttp.ClearCookies(http);
                return Results.NoContent();
            })
            .WithName("Logout").WithSummary("Çıkış: yenileme zinciri ve cihaz tanıması iptal edilir (belirteç bilinmese de aynı yanıt).")
            .Produces(StatusCodes.Status204NoContent);

        g.MapPost("change-pin", async (IDispatcher d, HttpContext http, IOptions<AuthOptions> o, ChangePinRequest r, CancellationToken ct) =>
            {
                Guard(http, o.Value);
                return AuthHttp.Deliver(http, await d.Send(new ChangePinCommand(r.CurrentPin, r.NewPin, AuthHttp.DeviceFrom(http, r.DeviceToken)), ct));
            })
            .RequireAuthorization()
            .WithName("ChangePin").WithSummary("Giriş yapmış kullanıcı: eski PIN + yeni PIN. Diğer tüm oturumlar kapanır; yeni belirteçler döner.")
            .Produces<AuthTokensDto>();

        // Personel: hane sorumlusunun günlük OTP SMS kotasını sıfırlar (izin: Households.OtpQuota.Reset; yalnızca muhasebe).
        app.MapGroup("/api/households").WithTags("Haneler").RequireAuthorization()
            .MapPost("{id:guid}/otp-quota/reset", (IDispatcher d, Guid id, CancellationToken ct) => d.Send(new ResetOtpQuotaCommand(id), ct))
            .WithName("ResetOtpQuota").WithSummary("Hane sorumlusunun günlük OTP (SMS) kotasını sıfırlar; OTP doğrulama kilitlerini kaldırır. Audit kaydı oluşur.")
            .Produces<OtpQuotaResetResult>();
        return app;
    }

    private static void Guard(HttpContext http, AuthOptions options)
    {
        if (AuthHttp.IsCookieMode(http.Request)) AuthHttp.EnsureSameOrigin(http, options);
    }
}

internal static class AuthErrorsPublic
{
    public static ApiException InvalidSession() => new(ApiErrorCodes.Unauthorized,
        "Oturum geçersiz ya da süresi dolmuş; yeniden giriş yapın.", StatusCodes.Status401Unauthorized);
}
