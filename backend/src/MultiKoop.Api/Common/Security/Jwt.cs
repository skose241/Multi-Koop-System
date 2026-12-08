using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Services;

namespace MultiKoop.Api.Common.Security;

/// <summary>Jwt yapılandırması. SigningKey: base64, en az 32 bayt.</summary>
public sealed class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "multikoop";
    public string Audience { get; set; } = "multikoop";
    public string? SigningKey { get; set; }
    public int AccessTokenMinutes { get; set; } = 15;

    public SymmetricSecurityKey GetKey()
    {
        if (string.IsNullOrWhiteSpace(SigningKey)) throw new InvalidOperationException("'Jwt:SigningKey' yapılandırması tanımlı değil.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(SigningKey); }
        catch (FormatException) { throw new InvalidOperationException("'Jwt:SigningKey' base64 olmalı."); }
        if (bytes.Length < 32) throw new InvalidOperationException("'Jwt:SigningKey' en az 32 bayt olmalı.");
        return new SymmetricSecurityKey(bytes);
    }
}

/// <summary>Erişim belirteci üretir. Belirteç yalnızca kullanıcı kimliğini (sub) taşır; izinler sunucudan okunur. Faz 1B giriş akışı bunu kullanır.</summary>
public interface IJwtTokenService
{
    string CreateAccessToken(Guid userId, out DateTimeOffset expiresAt) => CreateAccessToken(userId, 0, out expiresAt);

    /// <summary>"tv" (token version) talebi kullanıcının güncel <c>TokenVersion</c> değeriyle eşleşmezse belirteç reddedilir.</summary>
    string CreateAccessToken(Guid userId, int tokenVersion, out DateTimeOffset expiresAt);
}

public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider time) : IJwtTokenService
{
    public const string TokenVersionClaim = "tv";

    public string CreateAccessToken(Guid userId, int tokenVersion, out DateTimeOffset expiresAt)
    {
        var o = options.Value;
        var now = time.GetUtcNow();
        expiresAt = now.AddMinutes(o.AccessTokenMinutes);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            Subject = new ClaimsIdentity([new Claim("sub", userId.ToString()), new Claim(TokenVersionClaim, tokenVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer32)]),
            NotBefore = now.UtcDateTime,
            IssuedAt = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(o.GetKey(), SecurityAlgorithms.HmacSha256),
        });
    }
}

internal sealed class ConfigureJwtBearer(IOptions<JwtOptions> jwt) : IConfigureNamedOptions<JwtBearerOptions>
{
    public void Configure(JwtBearerOptions options) => Configure(JwtBearerDefaults.AuthenticationScheme, options);

    public void Configure(string? name, JwtBearerOptions options)
    {
        if (name != JwtBearerDefaults.AuthenticationScheme) return;
        var o = jwt.Value;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = o.Issuer,
            ValidAudience = o.Audience,
            IssuerSigningKey = o.GetKey(),
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "sub",
        };
        // Belirteç geçerli olsa bile kullanıcı yoksa ya da aktif değilse reddedilir; izinler her istekte sunucu önbelleğinden okunur.
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async ctx =>
            {
                var sub = ctx.Principal?.FindFirstValue("sub");
                if (!Guid.TryParse(sub, out var userId)) { ctx.Fail("Geçersiz belirteç."); return; }
                var access = await ctx.HttpContext.RequestServices.GetRequiredService<IPermissionCache>()
                    .GetAccess(userId, ctx.HttpContext.RequestAborted);
                if (access is not { Status: UserStatus.Active }) { ctx.Fail("Kullanıcı etkin değil."); return; }
                // Kullanıcının oturumları toplu iptal edildiyse (PIN sıfırlama, sorumlu değişimi, pasifleştirme) eski belirteç geçersizdir.
                var tv = int.TryParse(ctx.Principal!.FindFirstValue(JwtTokenService.TokenVersionClaim), out var parsed) ? parsed : 0;
                if (tv != access.TokenVersion) { ctx.Fail("Oturum iptal edildi."); return; }
                ctx.HttpContext.Items[CurrentUser.ItemKey] = access;
            },
        };
    }
}

public static class SecurityServiceCollectionExtensions
{
    public static IServiceCollection AddSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.Section));
        services.Configure<NationalIdOptions>(configuration.GetSection(NationalIdOptions.Section));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<INationalIdProtector, NationalIdProtector>();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        services.AddMemoryCache();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();

        services.AddAuthentication(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();
        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, ConfigureJwtBearer>();
        services.AddAuthorization();
        return services;
    }
}
