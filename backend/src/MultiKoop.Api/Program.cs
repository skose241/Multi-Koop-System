using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Common.Startup;
using MultiKoop.Api.Modules.Access;
using MultiKoop.Api.Modules.Advance;
using MultiKoop.Api.Modules.Reservations;
using MultiKoop.Api.Modules.Cash;
using MultiKoop.Api.Modules.Shop;
using MultiKoop.Api.Modules.Auth;
using MultiKoop.Api.Modules.Notifications;
using MultiKoop.Api.Modules.Households;
using MultiKoop.Api.Modules.Ledger;
using MultiKoop.Api.Modules.Milk;
using MultiKoop.Api.Modules.Prices;
using MultiKoop.Api.Modules.Settlement;
using MultiKoop.Api.Modules.System;
using MultiKoop.Api.Modules.Veterinary;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

StartupGuards.EnsureConnectionString(builder.Configuration, builder.Environment);
StartupGuards.EnsureSecurityConfiguration(builder.Configuration, builder.Environment);
StartupGuards.EnsureSmsConfiguration(builder.Configuration, builder.Environment);
StartupGuards.EnsureAuthOrigins(builder.Configuration, builder.Environment);

builder.Host.UseSerilog((ctx, services, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .ReadFrom.Services(services));

builder.Services.AddDbContext<AppDbContext>(o => o
    .UseNpgsql(builder.Configuration.GetConnectionString("Default"))
    .UseSnakeCaseNamingConvention());

builder.Services.AddSecurity(builder.Configuration);
// Gerçek istemci IP'si: yalnızca yapılandırılmış güvenilir vekillerden (Proxy:KnownProxies / Proxy:KnownNetworks) X-Forwarded-* kabul edilir.
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o => ForwardedHeadersSetup.Configure(o, builder.Configuration));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddCqrs(typeof(Program).Assembly);
builder.Services.AddApiErrors();
builder.Services.AddOpenApi(o => o.AddApiProblemSchema());

// CORS: web paneli ve API aynı alan adında sunulur (Caddy: panel "/", API "/api"), bu yüzden Production'da
// CORS gerekmez ve KAYDEDİLMEZ. Yalnızca Development'ta Vite dev sunucusu (localhost:5173) için açılır.
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddCors(o => o.AddPolicy("Development", p => p
        .WithOrigins("http://localhost:5173")
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials())); // web geliştirmede çerez modu (refresh çerezi) için
}

// Açılış: migration (Development/Testing), rol seed, değişmez kontrolü, ilk sistem sahibi, demo veri (yalnızca Development).
// Modüllerden ÖNCE kaydedilir: barındırılan hizmetler kayıt sırasıyla başlar; modüllerin arka plan işleri tablolar hazır olmadan çalışmasın.
builder.Services.AddHostedService<StartupInitializer>();

// Modüller (yeni modül = bir satır).
builder.Services.AddSystemModule();
builder.Services.AddAccessModule();
builder.Services.AddHouseholdsModule(builder.Configuration);
builder.Services.AddAuthModule(builder.Configuration, builder.Environment);
builder.Services.AddNotificationsModule(builder.Configuration);
builder.Services.AddLedgerModule(builder.Configuration);
builder.Services.AddPricesModule();
builder.Services.AddMilkModule(builder.Configuration, builder.Environment);
builder.Services.AddVeterinaryModule(builder.Configuration);
builder.Services.AddShopModule(builder.Configuration);
builder.Services.AddAdvanceModule(builder.Configuration);
builder.Services.AddCashModule(builder.Configuration);
builder.Services.AddReservationsModule(builder.Configuration);

var app = builder.Build();

// K2: Production'da güvenilir vekil yoksa gerçek istemci IP'si okunamaz (herkes tek IP görünür): açık uyarı.
if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing") && !StartupGuards.IsDocumentGeneration
    && !ForwardedHeadersSetup.IsConfigured(app.Configuration))
    app.Logger.LogWarning("{Message}", ForwardedHeadersSetup.UnconfiguredWarning);

app.UseForwardedHeaders(); // en başta: sonraki her bileşen (hız sınırı, kilitler, log) gerçek IP'yi görür
// Hata işleyicisinin DIŞINDA: istisna yanıta çevrildikten sonraki gerçek durum kodu (403, 409...) loglanır, hepsi "500" görünmez.
// Beklenmeyen istisnanın ayrıntısını ApiExceptionHandler yazar; istemci iptali 499 döner ve hata sayılmaz.
app.UseSerilogRequestLogging(o => o.GetLevel = (ctx, _, ex) =>
    ex is not null || ctx.Response.StatusCode >= 500
        ? Serilog.Events.LogEventLevel.Error
        : Serilog.Events.LogEventLevel.Information);
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.UseCors("Development");
    app.MapOpenApi(); // /openapi/v1.json
}

app.MapSystemEndpoints();
app.MapAccessEndpoints();
app.MapHouseholdsEndpoints();
app.MapAuthEndpoints();
app.MapNotificationsEndpoints();
app.MapLedgerEndpoints();
app.MapSettlementEndpoints();
app.MapPricesEndpoints();
app.MapMilkEndpoints();
app.MapVeterinaryEndpoints();
app.MapShopEndpoints();
app.MapAdvanceEndpoints();
app.MapCashEndpoints();
app.MapReservationsEndpoints();

app.Run();

// WebApplicationFactory<Program> için.
public partial class Program;
