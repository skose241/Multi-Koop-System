using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MultiKoop.Api.Common.Sms;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Auth.Services;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Notifications;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // ortak test veritabanı; başlangıç işleri (seed) yarışmasın

namespace MultiKoop.IntegrationTests;

/// <summary>Gerçek PostgreSQL ile çalışan uygulama. JWT'yi test yardımcısı üretir (giriş akışları Faz 1B).</summary>
public sealed class ApiFactory(Dictionary<string, string?>? extraSettings = null, Action<IServiceCollection>? configureServices = null) : WebApplicationFactory<Program>
{
    /// <summary>Gönderilen SMS'leri tutar (gerçek SMS yok).</summary>
    public CapturingSmsSender Sms { get; } = new();
    /// <summary>Gönderilen push'ları tutar (Expo'ya hiçbir şey gitmez).</summary>
    public CapturingPushSender Push { get; } = new();
    /// <summary>Zamanı ileri alınabilen saat (kilit/oturum süresi testleri).</summary>
    public MutableTimeProvider Clock { get; } = new();

    public static readonly string EncryptionKey = Convert.ToBase64String(Enumerable.Repeat((byte)'e', 32).ToArray());
    public static readonly string HashKey = Convert.ToBase64String(Enumerable.Repeat((byte)'h', 32).ToArray());
    public static readonly string JwtKey = Convert.ToBase64String(Enumerable.Repeat((byte)'j', 32).ToArray());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", DbFactAttribute.ConnectionString ?? "Host=unused");
        builder.UseSetting("Initialization:RunInTesting", "true");
        ApplySecuritySettings(builder);
        builder.UseSetting("Auth:Worker:Enabled", "false"); // testler işleri açıkça çalıştırır (RunJobs)
        builder.UseSetting("Advance:Expiry:Enabled", "false"); // testler süre dolumunu açıkça çalıştırır
        builder.UseSetting("Reservations:Expiry:Enabled", "false"); // rezervasyon süre dolumu da açıkça çalıştırılır
        builder.UseSetting("Push:Enabled", "false"); // testler push işlerini açıkça çalıştırır (RunPush)
        builder.UseSetting("Auth:RateLimit:PerMinute", "1000000");
        builder.UseSetting("Auth:Otp:ResendCooldownSeconds", "0");
        foreach (var (k, v) in extraSettings ?? []) builder.UseSetting(k, v);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISmsSender>();
            services.AddSingleton<ISmsSender>(Sms);
            services.RemoveAll<IPushSender>();
            services.AddSingleton<IPushSender>(Push);
            services.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, TestRemoteIpFilter>();
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            configureServices?.Invoke(services);
        });
    }

    /// <summary>Testing ortamında güvenlik anahtarları (JWT imza, TC şifreleme/HMAC) test değerleriyle verilir.</summary>
    public static void ApplySecuritySettings(IWebHostBuilder builder)
    {
        builder.UseSetting("NationalId:EncryptionKey", EncryptionKey);
        builder.UseSetting("NationalId:HashKey", HashKey);
        builder.UseSetting("Jwt:SigningKey", JwtKey);
    }

    public async Task<TResult> WithDb<TResult>(Func<AppDbContext, INationalIdProtector, Task<TResult>> work)
    {
        using var scope = Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>(), scope.ServiceProvider.GetRequiredService<INationalIdProtector>());
    }

    public Task WithDb(Func<AppDbContext, INationalIdProtector, Task> work) => WithDb<int>(async (db, p) => { await work(db, p); return 0; });

    public HttpClient ClientFor(Guid userId)
    {
        var client = CreateClient();
        using var scope = Services.CreateScope();
        var version = scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == userId).Select(u => u.TokenVersion).SingleOrDefault();
        var token = Services.GetRequiredService<IJwtTokenService>().CreateAccessToken(userId, version, out _);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static int _ipCounter = Random.Shared.Next(1, 100);
    /// <summary>Her çağrıda benzersiz sahte istemci IP'si (TestServer'da uzak IP yok; X-Test-Remote-Ip ile verilir).</summary>
    public static string NewIp() { var n = Interlocked.Increment(ref _ipCounter); return $"10.{n / 62500 % 250}.{n / 250 % 250}.{n % 250 + 1}"; }

    // ---- Test verisi (her çağrı benzersiz TC/telefon/üye no üretir) ----
    private static readonly Random Rng = new();
    public static string NewTc() { lock (Rng) return NationalId.Complete($"{Rng.Next(1, 10)}{Rng.Next(0, 100_000_000):00000000}"); }
    public static string NewPhone() { lock (Rng) return $"5{Rng.Next(0, 1_000_000_000):000000000}"; }
    public static string NewMemberNo() { lock (Rng) return $"T{Rng.Next(0, 100_000_000):00000000}{Rng.Next(0, 1000):000}"; }

    public sealed record TestUser(Guid UserId, Guid PersonId, string Tc, string Phone, Guid? HouseholdId);

    /// <summary>Verilen rol anahtarlarına sahip kullanıcı; isteğe bağlı olarak yeni bir haneye sorumlu.</summary>
    public Task<TestUser> CreateUser(string[] roleKeys, bool withHousehold = false, UserStatus status = UserStatus.Active) =>
        WithDb(async (db, protector) =>
        {
            var tc = NewTc(); var phone = NewPhone();
            PhoneNumber.TryNormalize(phone, out var normalized);
            var now = DateTimeOffset.UtcNow;
            var person = new Person { Id = Guid.CreateVersion7(), FullName = "Test Kişi", NationalIdEncrypted = protector.Encrypt(tc), NationalIdHash = protector.Hash(tc), Phone = normalized, CreatedAt = now };
            var user = new User { Id = Guid.CreateVersion7(), PersonId = person.Id, Status = status, CreatedAt = now };
            db.Persons.Add(person);
            db.Users.Add(user);
            foreach (var key in roleKeys)
            {
                var roleId = await db.Roles.Where(r => r.Key == key).Select(r => r.Id).SingleAsync();
                db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = roleId, AssignedAt = now });
            }
            Guid? householdId = null;
            if (withHousehold)
            {
                var h = new Household { Id = Guid.CreateVersion7(), MemberNo = NewMemberNo(), DisplayName = "Test Hane", CreatedAt = now };
                db.Households.Add(h);
                db.HouseholdResponsibles.Add(new HouseholdResponsible { Id = Guid.CreateVersion7(), HouseholdId = h.Id, PersonId = person.Id, ValidFrom = now });
                householdId = h.Id;
            }
            await db.SaveChangesAsync();
            return new TestUser(user.Id, person.Id, tc, phone, householdId);
        });

    public Task<Guid> RoleId(string key) => WithDb((db, _) => db.Roles.Where(r => r.Key == key).Select(r => r.Id).SingleAsync());

    /// <summary>Bekleyen OTP isteklerini / uyarı SMS'lerini işler (arka plan çalışanının yaptığı iş).</summary>
    public async Task<int> RunJobs()
    {
        // Kuyruk boşalana kadar (önceki testlerden kalan işler de dahil; paylaşılan test veritabanı) birkaç tur.
        var total = 0;
        for (var i = 0; i < 20; i++)
        {
            using var scope = Services.CreateScope();
            var n = await scope.ServiceProvider.GetRequiredService<IAuthJobProcessor>().ProcessPending(CancellationToken.None);
            total += n;
            if (n == 0) break;
        }
        return total;
    }

    public const string StrongPin = "739402";

    /// <summary>OTP ister, işi çalıştırır, SMS'ten kodu okur (test yardımcısı).</summary>
    public async Task<string> RequestOtpCode(TestUser u, HttpClient? client = null)
    {
        client ??= CreateClient();
        Sms.Clear();
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/otp/request") { Content = JsonContent.Create(new { nationalId = u.Tc, phone = u.Phone }) };
        req.Headers.Add("X-Test-Remote-Ip", NewIp());
        var r = await client.SendAsync(req);
        r.EnsureSuccessStatusCode();
        await RunJobs();
        return Sms.LastCodeFor(PhoneNumber.TryNormalize(u.Phone, out var p) ? p : u.Phone)
            ?? throw new InvalidOperationException("OTP SMS'i gönderilmedi.");
    }

    /// <summary>Aktif kullanıcıya OTP akışıyla PIN verir; dönen belirteçler.</summary>
    public async Task<TokenBody> ActivateWithPin(TestUser u, string pin = StrongPin, HttpClient? client = null)
    {
        client ??= CreateClient();
        var code = await RequestOtpCode(u, client);
        var r = await client.PostAsJsonAsync("/api/auth/otp/verify", new { nationalId = u.Tc, code, newPin = pin });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<TokenBody>())!;
    }

    public sealed record TokenBody(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string? RefreshToken, DateTimeOffset RefreshTokenExpiresAt, string? DeviceToken);
}

/// <summary>Test TestServer'ında uzak IP olmadığı için X-Test-Remote-Ip başlığıyla simüle eder (ForwardedHeaders'tan ÖNCE çalışır).</summary>
public sealed class TestRemoteIpFilter : Microsoft.AspNetCore.Hosting.IStartupFilter
{
    public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
    {
        app.Use(async (ctx, nxt) =>
        {
            if (ctx.Request.Headers.TryGetValue("X-Test-Remote-Ip", out var v) && System.Net.IPAddress.TryParse(v.ToString(), out var ip))
                ctx.Connection.RemoteIpAddress = ip;
            await nxt();
        });
        next(app);
    };
}

public sealed class CapturingSmsSender : ISmsSender
{
    private readonly List<SmsMessage> _messages = [];
    public IReadOnlyList<SmsMessage> Messages { get { lock (_messages) return _messages.ToList(); } }
    public void Clear() { lock (_messages) _messages.Clear(); }
    /// <summary>Doğruysa gönderim hata verir (sağlayıcı kesintisi).</summary>
    public volatile bool Throw;
    public Task SendAsync(SmsMessage message, CancellationToken ct)
    {
        if (Throw) throw new HttpRequestException("test: SMS sağlayıcısına ulaşılamadı");
        lock (_messages) _messages.Add(message);
        return Task.CompletedTask;
    }

    public string? LastCodeFor(string phoneE164)
    {
        var m = Messages.LastOrDefault(x => x.PhoneE164 == phoneE164 && x.Kind == SmsKind.Otp);
        return m is null ? null : System.Text.RegularExpressions.Regex.Match(m.Text, @"\d{6}").Value;
    }
}

public sealed class MutableTimeProvider : TimeProvider
{
    private long _offsetTicks;
    public void Advance(TimeSpan by) => Interlocked.Add(ref _offsetTicks, by.Ticks);
    public override DateTimeOffset GetUtcNow() => base.GetUtcNow().AddTicks(Interlocked.Read(ref _offsetTicks));
}
