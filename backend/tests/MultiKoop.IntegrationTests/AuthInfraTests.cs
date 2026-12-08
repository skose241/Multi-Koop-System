using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MultiKoop.Api.Common.Sms;
using MultiKoop.Api.Modules.Auth.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Sahte X-Forwarded-For: güvenilmeyen kaynaktan gelen başlık IP'yi değiştiremez.</summary>
public sealed class AuthForwardedIpTests : AuthTestBase
{
    protected override Dictionary<string, string?>? Settings => new() { ["Proxy:KnownProxies:0"] = "10.9.9.9" };

    [DbFact]
    public async Task Spoofed_forwarded_for_from_untrusted_source_cannot_evade_the_ip_lock()
    {
        var (u, _) = await UserWithPin();
        for (var i = 1; i <= 5; i++)
            await Login(u.Tc, "000001", null, "9.9.9.9", ("X-Forwarded-For", $"1.1.1.{i}"));
        var r = await Login(u.Tc, ApiFactory.StrongPin, null, "9.9.9.9", ("X-Forwarded-For", "7.7.7.7"));
        Assert.Equal(HttpStatusCode.TooManyRequests, r.StatusCode);
    }

    [DbFact]
    public async Task Trusted_proxy_forwards_real_client_ip_and_spoofed_prefix_is_ignored()
    {
        var (u, _) = await UserWithPin();
        for (var i = 1; i <= 5; i++)
            await Login(u.Tc, "000001", null, "10.9.9.9", ("X-Forwarded-For", $"6.6.6.{i}, 3.3.3.3"));
        // Aynı gerçek istemci (3.3.3.3), farklı sahte önek: kilitli
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(u.Tc, ApiFactory.StrongPin, null, "10.9.9.9", ("X-Forwarded-For", "8.8.8.8, 3.3.3.3"))).StatusCode);
        // Başka gerçek istemci etkilenmez
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, ApiFactory.StrongPin, null, "10.9.9.9", ("X-Forwarded-For", "4.4.4.4"))).StatusCode);
    }
}

public sealed class AuthQuotaTests : AuthTestBase
{
    private sealed class Flaky(CapturingSmsSender inner) : ISmsSender
    {
        public bool Fail;
        public Task SendAsync(SmsMessage m, CancellationToken ct) => Fail ? throw new InvalidOperationException("sağlayıcı hatası") : inner.SendAsync(m, ct);
    }
    private static readonly Flaky Sender = new(new CapturingSmsSender());

    protected override Dictionary<string, string?>? Settings => new() { ["Auth:Otp:MaxPerPersonPerDay"] = "2" };
    protected override Action<IServiceCollection>? Services => s =>
    {
        s.AddSingleton<ISmsSender>(sp => Sender);
    };

    [DbFact]
    public async Task Quota_counts_only_really_sent_sms_and_response_never_changes()
    {
        var u = await F.CreateUser([]);
        var bodies = new List<string>();
        Sender.Fail = true; // başarısız gönderimler kotayı tüketmez
        for (var i = 0; i < 3; i++) { bodies.Add(await (await Post("/api/auth/otp/request", new { nationalId = u.Tc, phone = u.Phone })).Content.ReadAsStringAsync()); await F.RunJobs(); }
        Assert.Equal(0, await Db(db => db.SmsLog.CountAsync(s => s.PersonId == u.PersonId)));
        Sender.Fail = false;
        for (var i = 0; i < 4; i++) { bodies.Add(await (await Post("/api/auth/otp/request", new { nationalId = u.Tc, phone = u.Phone })).Content.ReadAsStringAsync()); await F.RunJobs(); }
        Assert.Equal(2, await Db(db => db.SmsLog.CountAsync(s => s.PersonId == u.PersonId && s.Kind == SmsKind.Otp))); // kota dolunca sessizce gönderilmez
        Assert.Single(bodies.Distinct());
    }
}

public sealed class AuthLoggingTests : AuthTestBase
{
    /// <summary>Uygulamanın Serilog hattına (ReadFrom.Services) takılan sink: tüm uygulama logları buraya düşer.</summary>
    private sealed class Capture : Serilog.Core.ILogEventSink
    {
        public List<string> Lines { get; } = [];
        public void Emit(Serilog.Events.LogEvent e) { lock (Lines) Lines.Add(e.RenderMessage() + e.Exception); }
    }

    private static readonly Capture Logs = new();
    private sealed class Tee(CapturingSmsSender cap, ConsoleSmsSender real) : ISmsSender
    {
        public CapturingSmsSender Cap => cap;
        public async Task SendAsync(SmsMessage m, CancellationToken ct) { await real.SendAsync(m, ct); await cap.SendAsync(m, ct); }
    }

    protected override Action<IServiceCollection>? Services => s =>
    {
        s.AddSingleton<Serilog.Core.ILogEventSink>(Logs);
        s.AddSingleton<ISmsSender>(sp => new Tee(new CapturingSmsSender(),
            new ConsoleSmsSender(sp.GetRequiredService<ILoggerFactory>().CreateLogger<ConsoleSmsSender>(), sp.GetRequiredService<IHostEnvironment>())));
    };

    [DbFact]
    public async Task Otp_tc_pin_and_tokens_are_never_logged_outside_development()
    {
        var u = await F.CreateUser([]);
        Assert.NotEqual("Development", F.Services.GetRequiredService<IHostEnvironment>().EnvironmentName);
        await Post("/api/auth/otp/request", new { nationalId = u.Tc, phone = u.Phone });
        await F.RunJobs();
        var tee = (Tee)F.Services.GetRequiredService<ISmsSender>();
        var phone = Api.Common.Security.PhoneNumber.TryNormalize(u.Phone, out var p) ? p : "";
        var code = tee.Cap.LastCodeFor(phone)!;
        Assert.NotNull(code);
        var session = await Tokens(await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code, newPin = ApiFactory.StrongPin }));
        await Login(u.Tc, "000001");
        await Login(u.Tc, ApiFactory.StrongPin);

        string all; lock (Logs.Lines) all = string.Join(Environment.NewLine, Logs.Lines);
        Assert.Contains("Sahte SMS gönderildi", all); // gönderici çalıştı ama içerik yazmadı
        foreach (var secret in new[] { code, u.Tc, u.Phone, phone, ApiFactory.StrongPin, session.RefreshToken!, session.AccessToken, session.DeviceToken! })
            Assert.DoesNotContain(secret, all);
    }
}

public sealed class AuthRateLimitTests : AuthTestBase
{
    protected override Dictionary<string, string?>? Settings => new() { ["Auth:RateLimit:PerMinute"] = "3" };

    [DbFact]
    public async Task Auth_endpoints_are_rate_limited_per_ip_with_a_problem_response()
    {
        HttpResponseMessage? last = null;
        for (var i = 0; i < 4; i++) last = await Post("/api/auth/login", new { nationalId = ApiFactory.NewTc(), pin = "000001" }, "5.5.5.5");
        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
        Assert.Equal("too_many_requests", ProblemCode(await Json(last)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post("/api/auth/login", new { nationalId = ApiFactory.NewTc(), pin = "000001" }, "5.5.5.6")).StatusCode); // başka IP etkilenmez
    }
}

public sealed class AuthWorkerTests : AuthTestBase
{
    protected override Dictionary<string, string?>? Settings => new() { ["Auth:Worker:Enabled"] = "true", ["Auth:Worker:PollSeconds"] = "1" };

    [DbFact]
    public async Task Background_worker_sends_the_queued_otp()
    {
        var u = await F.CreateUser([]);
        F.Sms.Clear();
        await Post("/api/auth/otp/request", new { nationalId = u.Tc, phone = u.Phone });
        var phone = Api.Common.Security.PhoneNumber.TryNormalize(u.Phone, out var p) ? p : "";
        for (var i = 0; i < 40 && F.Sms.LastCodeFor(phone) is null; i++) await Task.Delay(250);
        Assert.NotNull(F.Sms.LastCodeFor(phone));
    }
}
