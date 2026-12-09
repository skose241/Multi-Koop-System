using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Modules.Access.Domain;
using static MultiKoop.IntegrationTests.ApiFactory;

namespace MultiKoop.IntegrationTests;

/// <summary>Giriş akışı testleri için ortak yardımcılar. Her test kendi fabrikasını başlatır (saat/ayar yalıtımı).</summary>
public abstract class AuthTestBase : IAsyncLifetime
{
    protected ApiFactory F = null!;
    protected virtual Dictionary<string, string?>? Settings => null;
    protected virtual Action<Microsoft.Extensions.DependencyInjection.IServiceCollection>? Services => null;

    public virtual async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(DbFactAttribute.ConnectionString)) return;
        F = new ApiFactory(Settings, Services);
        F.CreateClient();
        // Ortak test veritabanı: önceki testlerden kalan bekleyen kuyruk işleri (yeniden deneme bekleyen SMS, OTP işi) bu testin RunJobs
        // çağrılarında işlenip SMS/sayaç sonuçlarını kirletmesin; yarım kalmış işler kapatılır.
        await F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(
            "UPDATE sms_outbox SET processed_at = now() WHERE processed_at IS NULL AND failed_at IS NULL;" +
            "UPDATE otp_request_jobs SET processed_at = now() WHERE processed_at IS NULL AND failed_at IS NULL;"));
    }

    public async Task DisposeAsync() { if (F is not null) await F.DisposeAsync(); }

    protected static string NewIp() => ApiFactory.NewIp();

    protected static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    protected static HttpRequestMessage Req(HttpMethod m, string path, object? body = null, string? ip = null, params (string, string)[] headers)
    {
        var req = new HttpRequestMessage(m, path);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (ip is not null) req.Headers.Add("X-Test-Remote-Ip", ip);
        foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, v);
        return req;
    }

    protected Task<HttpResponseMessage> Post(string path, object? body, string? ip = null, params (string, string)[] headers) =>
        F.CreateClient().SendAsync(Req(HttpMethod.Post, path, body, ip ?? NewIp(), headers));

    protected Task<HttpResponseMessage> Login(string tc, string pin, string? deviceToken = null, string? ip = null, params (string, string)[] headers) =>
        Post("/api/auth/login", new { nationalId = tc, pin, deviceToken }, ip, headers);

    protected Task<HttpResponseMessage> Refresh(string? token) => Post("/api/auth/refresh", new { refreshToken = token });

    protected static async Task<TokenBody> Tokens(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<TokenBody>())!;
    }

    protected HttpClient Bearer(string accessToken)
    {
        var c = F.CreateClient();
        c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        return c;
    }

    /// <summary>Kullanıcı + PIN (OTP akışıyla) + ilk oturum.</summary>
    protected async Task<(TestUser User, TokenBody Tokens)> UserWithPin(bool household = false, UserStatus status = UserStatus.Active, string[]? roles = null)
    {
        var u = await F.CreateUser(roles ?? [], household, status);
        return (u, await F.ActivateWithPin(u));
    }

    /// <summary>Yanlış PIN ile verilen sayıda deneme (her biri farklı IP'den ya da verilen IP'den); durum kodlarını döner.</summary>
    protected async Task<List<HttpStatusCode>> WrongLogins(string tc, int count, Func<int, string>? ip = null, string? device = null)
    {
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < count; i++)
            codes.Add((await Login(tc, "000001", device, ip?.Invoke(i) ?? NewIp())).StatusCode);
        return codes;
    }

    protected Task<T> Db<T>(Func<MultiKoop.Api.Common.Persistence.AppDbContext, Task<T>> work) => F.WithDb((db, _) => work(db));

    /// <summary>Operasyon adı + hedef kullanıcıya göre audit kaydı sayısı (ayrıntı jsonb olduğundan süzme istemci tarafında).</summary>
    protected Task<int> AuditCount(string operation, Guid targetUserId) => Db(async db =>
        (await db.AuditLogs.Where(a => a.Operation == operation).Select(a => a.Details).ToListAsync()).Count(d => d is not null && d.Contains(targetUserId.ToString())));

    protected Task<string> TcHash(string tc) => F.WithDb((_, p) => Task.FromResult(p.Hash(tc)));

    protected static string ProblemCode(JsonElement body) => body.GetProperty("code").GetString()!;
}
