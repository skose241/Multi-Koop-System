using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Common.Sms;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Auth.Policies;
using MultiKoop.Api.Modules.Auth.Services;

namespace MultiKoop.UnitTests;

public class PinPolicyTests
{
    private const string Tc = "10000000146";
    private const string Phone = "+905551234567";

    [Theory]
    [InlineData("111111", PinViolation.AllSameDigits)]
    [InlineData("000000", PinViolation.AllSameDigits)]
    [InlineData("123456", PinViolation.Sequential)]
    [InlineData("654321", PinViolation.Sequential)]
    [InlineData("345678", PinViolation.Sequential)]
    [InlineData("567890", PinViolation.Sequential)]   // 9->0 döngüsel
    [InlineData("890123", PinViolation.Sequential)]   // döngüsel artan
    [InlineData("321098", PinViolation.Sequential)]   // döngüsel azalan
    [InlineData("121212", PinViolation.RepeatingPattern)]
    [InlineData("123123", PinViolation.RepeatingPattern)]
    [InlineData("112233", PinViolation.RepeatingPattern)]
    [InlineData("445566", PinViolation.RepeatingPattern)]
    [InlineData("737373", PinViolation.RepeatingPattern)]
    [InlineData("482482", PinViolation.RepeatingPattern)]
    [InlineData("198504", PinViolation.BirthYear)]
    [InlineData("200112", PinViolation.BirthYear)]
    [InlineData("19", PinViolation.Format)]
    [InlineData("12345a", PinViolation.Format)]
    [InlineData("1234567", PinViolation.Format)]
    [InlineData("", PinViolation.Format)]
    [InlineData(null, PinViolation.Format)]
    public void Weak_pins_are_rejected_with_the_matching_rule(string? pin, PinViolation expected) =>
        Assert.Equal(expected, PinPolicy.Check(pin, Tc, Phone));

    [Theory]
    [InlineData("739402")]
    [InlineData("481516")]
    [InlineData("905317")]   // 90 ile başlar ama ne 19/20 ne telefon parçası
    [InlineData("246810")]   // artış 2: ardışık değil
    public void Strong_pins_pass(string pin) => Assert.Equal(PinViolation.None, PinPolicy.Check(pin, Tc, Phone));

    [Fact]
    public void Any_six_digit_window_of_the_national_id_is_rejected()
    {
        for (var i = 0; i <= Tc.Length - 6; i++)
        {
            var window = Tc.Substring(i, 6);
            var violation = PinPolicy.Check(window, Tc, null);
            Assert.NotEqual(PinViolation.None, violation); // başka bir kurala takılabilir (örn. 000000/doğum yılı); her hâlde reddedilir
        }
        Assert.Equal(PinViolation.ContainsNationalId, PinPolicy.Check("837915", "58379150012", null));
        Assert.Equal(PinViolation.None, PinPolicy.Check("837915", "58379160012", null)); // parça yok
    }

    [Theory]
    [InlineData("555123")]   // 5551234567
    [InlineData("551234")]
    [InlineData("512345")]
    [InlineData("123456")]   // sıralı kuralı da yakalar; yine de reddedilir
    [InlineData("234567")]
    [InlineData("345678")]
    public void Phone_windows_are_rejected(string pin) => Assert.NotEqual(PinViolation.None, PinPolicy.Check(pin, null, Phone));

    [Fact]
    public void Phone_window_with_country_and_trunk_prefix_is_rejected()
    {
        Assert.Equal(PinViolation.ContainsPhone, PinPolicy.Check("905837", null, "+905837461920")); // 90 + 5837...
        Assert.Equal(PinViolation.ContainsPhone, PinPolicy.Check("058374", null, "+905837461920")); // 0 + 58374...
        Assert.Equal(PinViolation.ContainsPhone, PinPolicy.Check("837461", null, "+905837461920"));
        Assert.Equal(PinViolation.None, PinPolicy.Check("837462", null, "+905837461920"));
    }

    [Fact]
    public void Every_violation_has_a_turkish_message_naming_the_rule()
    {
        foreach (var v in Enum.GetValues<PinViolation>().Where(v => v != PinViolation.None))
            Assert.False(string.IsNullOrWhiteSpace(PinPolicy.Message(v)));
        Assert.Contains("aynı", PinPolicy.Message(PinViolation.AllSameDigits));
        Assert.Contains("ardışık", PinPolicy.Message(PinViolation.Sequential));
        Assert.Contains("doğum yılı", PinPolicy.Message(PinViolation.BirthYear));
        Assert.Contains("TC", PinPolicy.Message(PinViolation.ContainsNationalId));
        Assert.Contains("telefon", PinPolicy.Message(PinViolation.ContainsPhone));
    }
}

public class OtpPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Generated_codes_are_six_digits_and_varied()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => OtpPolicy.Generate()).ToList();
        Assert.All(codes, c => Assert.True(OtpPolicy.IsWellFormed(c)));
        Assert.True(codes.Distinct().Count() > 150);
    }

    [Theory]
    [InlineData("123456", true)]
    [InlineData("12345", false)]
    [InlineData("1234567", false)]
    [InlineData("12345a", false)]
    [InlineData(null, false)]
    public void Well_formed(string? code, bool expected) => Assert.Equal(expected, OtpPolicy.IsWellFormed(code));

    [Fact]
    public void Evaluate_follows_the_rules_in_order()
    {
        var exp = Now.AddMinutes(5);
        Assert.Equal(OtpOutcome.Ok, OtpPolicy.Evaluate(Now, exp, 0, 5, false, true));
        Assert.Equal(OtpOutcome.Wrong, OtpPolicy.Evaluate(Now, exp, 4, 5, false, false));
        Assert.Equal(OtpOutcome.TooManyAttempts, OtpPolicy.Evaluate(Now, exp, 5, 5, false, true)); // hak bitti: doğru kod da kabul edilmez
        Assert.Equal(OtpOutcome.Expired, OtpPolicy.Evaluate(exp, exp, 0, 5, false, true));
        Assert.Equal(OtpOutcome.Unusable, OtpPolicy.Evaluate(Now, exp, 0, 5, true, true));
    }
}

public class LockPolicyTests
{
    private static readonly LockOptions O = new();
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Defaults_match_claude_md()
    {
        Assert.Equal((5, 15, 15), (O.IpPairMaxFailures, O.IpPairWindowMinutes, O.IpPairLockMinutes));
        Assert.Equal((30, 60, 60), (O.TcWideMaxFailures, O.TcWideWindowMinutes, O.TcWideLockMinutes));
        Assert.Equal(3, O.WideLocksToInvalidatePin);
        Assert.Equal((24, 30), (O.WideLockCountWindowHours, O.OwnerActiveDays));
        Assert.Equal((5, 15, 15), (O.OtpIpMaxFailures, O.OtpIpWindowMinutes, O.OtpIpLockMinutes));
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void Otp_ip_threshold(int n, bool locks) => Assert.Equal(locks, LockPolicy.OtpIpShouldLock(O, n));

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    public void Ip_pair_threshold(int n, bool locks) => Assert.Equal(locks, LockPolicy.IpPairShouldLock(O, n));

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)]
    public void Tc_wide_threshold(int n, bool locks) => Assert.Equal(locks, LockPolicy.TcWideShouldLock(O, n));

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(3, false, true)]
    [InlineData(4, false, true)]
    [InlineData(3, true, false)]   // hesap sahibi yakın zamanda tanınan cihazından girdi: PIN geçersizleşmez
    [InlineData(9, true, false)]
    public void Pin_is_invalidated_after_three_wide_locks_in_window_only_if_owner_is_inactive(int n, bool ownerActive, bool invalidated) =>
        Assert.Equal(invalidated, LockPolicy.ShouldInvalidatePin(O, n, ownerActive));

    [Theory]
    [InlineData(9, false)]
    [InlineData(10, true)]
    public void Recognized_device_safety_net(int n, bool demoted) => Assert.Equal(demoted, LockPolicy.DeviceShouldBeDemoted(O, n));

    [Fact]
    public void Locks_apply_only_to_unrecognized_devices()
    {
        Assert.True(LockPolicy.LocksApplyTo(false));
        Assert.False(LockPolicy.LocksApplyTo(true));
    }

    [Fact]
    public void Alerts_are_diluted_to_one_per_interval()
    {
        Assert.True(LockPolicy.ShouldAlert(O, Now, null));
        Assert.False(LockPolicy.ShouldAlert(O, Now, Now.AddMinutes(-59)));
        Assert.True(LockPolicy.ShouldAlert(O, Now, Now.AddMinutes(-60)));
    }

    [Fact]
    public void Device_recognition_requires_same_user_not_revoked_and_recent_activity()
    {
        var user = Guid.NewGuid();
        var period = TimeSpan.FromDays(90);
        Assert.True(DeviceRecognition.IsRecognized(user, user, null, Now.AddDays(-10), Now, period));
        Assert.False(DeviceRecognition.IsRecognized(user, Guid.NewGuid(), null, Now.AddDays(-10), Now, period)); // başka kullanıcı
        Assert.False(DeviceRecognition.IsRecognized(user, null, null, Now.AddDays(-10), Now, period));          // kayıtsız TC
        Assert.False(DeviceRecognition.IsRecognized(user, user, Now.AddDays(-1), Now.AddDays(-10), Now, period)); // iptal
        Assert.False(DeviceRecognition.IsRecognized(user, user, null, Now.AddDays(-91), Now, period));          // süre doldu
        Assert.False(DeviceRecognition.IsRecognized(null, user, null, Now, Now, period));                       // bilinmeyen cihaz
    }
}

public class ClientIpTests
{
    private static async Task<string?> Resolve(IConfiguration config, string remote, string? xff)
    {
        var options = new ForwardedHeadersOptions();
        ForwardedHeadersSetup.Configure(options, config);
        string? seen = null;
        var mw = new ForwardedHeadersMiddleware(ctx => { seen = ctx.Connection.RemoteIpAddress?.ToString(); return Task.CompletedTask; },
            NullLoggerFactory.Instance, Options.Create(options));
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        if (xff is not null) http.Request.Headers["X-Forwarded-For"] = xff;
        await mw.Invoke(http);
        return seen;
    }

    private static IConfiguration Config(params (string, string)[] kv) =>
        new ConfigurationBuilder().AddInMemoryCollection(kv.Select(x => new KeyValuePair<string, string?>(x.Item1, x.Item2))).Build();

    [Fact]
    public async Task Without_configured_proxies_forwarded_header_is_ignored_even_from_loopback()
    {
        Assert.Equal("127.0.0.1", await Resolve(Config(), "127.0.0.1", "6.6.6.6"));
        Assert.Equal("9.9.9.9", await Resolve(Config(), "9.9.9.9", "6.6.6.6"));
    }

    [Fact]
    public async Task Header_from_untrusted_source_cannot_change_the_ip()
    {
        var cfg = Config(("Proxy:KnownProxies:0", "10.0.0.1"));
        Assert.Equal("9.9.9.9", await Resolve(cfg, "9.9.9.9", "1.2.3.4"));
    }

    [Fact]
    public async Task Trusted_proxy_forwards_the_client_ip_and_spoofed_left_values_are_ignored()
    {
        var cfg = Config(("Proxy:KnownProxies:0", "10.0.0.1"));
        Assert.Equal("1.2.3.4", await Resolve(cfg, "10.0.0.1", "1.2.3.4"));
        Assert.Equal("1.2.3.4", await Resolve(cfg, "10.0.0.1", "6.6.6.6, 1.2.3.4")); // istemcinin eklediği sol değer yok sayılır
    }

    [Fact]
    public async Task Known_network_cidr_is_trusted()
    {
        var cfg = Config(("Proxy:KnownNetworks:0", "172.16.0.0/12"));
        Assert.Equal("1.2.3.4", await Resolve(cfg, "172.18.0.5", "1.2.3.4"));
        Assert.Equal("8.8.8.8", await Resolve(cfg, "8.8.8.8", "1.2.3.4"));
    }
}

public class SmsSenderTests
{
    private sealed class ListLogger : ILogger<ConsoleSmsSender>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "t";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    [Fact]
    public async Task Otp_text_is_logged_only_in_development()
    {
        var dev = new ListLogger();
        await new ConsoleSmsSender(dev, new Env("Development")).SendAsync(new SmsMessage("+905551234567", "kodunuz: 482915", SmsKind.Otp), default);
        Assert.Contains(dev.Lines, l => l.Contains("482915"));
        Assert.DoesNotContain(dev.Lines, l => l.Contains("+905551234567")); // telefon maskeli

        foreach (var env in new[] { "Production", "Staging", "Testing" })
        {
            var other = new ListLogger();
            await new ConsoleSmsSender(other, new Env(env)).SendAsync(new SmsMessage("+905551234567", "kodunuz: 482915", SmsKind.Otp), default);
            Assert.NotEmpty(other.Lines);
            Assert.DoesNotContain(other.Lines, l => l.Contains("482915") || l.Contains("5551234567"));
        }
    }

    [Fact]
    public void Production_without_a_real_sms_provider_refuses_to_start()
    {
        var empty = new ConfigurationBuilder().Build();
        var ex = Assert.Throws<InvalidOperationException>(() => StartupGuards.EnsureSmsConfiguration(empty, new Env("Production")));
        Assert.Contains("SMS", ex.Message);
        var fake = new ConfigurationBuilder().AddInMemoryCollection([new("Sms:Provider", "Console")]).Build();
        Assert.Throws<InvalidOperationException>(() => StartupGuards.EnsureSmsConfiguration(fake, new Env("Production")));
        Assert.Throws<InvalidOperationException>(() => StartupGuards.EnsureSmsConfiguration(fake, new Env("Staging")));
        StartupGuards.EnsureSmsConfiguration(empty, new Env("Development")); // geliştirmede serbest
        StartupGuards.EnsureSmsConfiguration(empty, new Env("Testing"));
    }
}

public class PinHasherAndCryptoTests
{
    private static PinHasher Hasher() => new(new NationalIdProtector(Options.Create(new NationalIdOptions
    {
        EncryptionKey = Convert.ToBase64String(Enumerable.Repeat((byte)'e', 32).ToArray()),
        HashKey = Convert.ToBase64String(Enumerable.Repeat((byte)'h', 32).ToArray()),
    })));

    [Fact]
    public void Pin_hash_verifies_only_for_same_user_and_pin()
    {
        var h = Hasher();
        var user = Guid.NewGuid();
        var hash = h.Hash(user, "739402");
        Assert.DoesNotContain("739402", hash);
        Assert.True(h.Verify(user, hash, "739402"));
        Assert.False(h.Verify(user, hash, "739403"));
        Assert.False(h.Verify(Guid.NewGuid(), hash, "739402")); // başka kullanıcının mühürü
        Assert.False(h.Verify(user, null, "739402"));            // özet yok: sahte doğrulama, false
    }

    [Fact]
    public void Tokens_are_random_urlsafe_and_hash_is_stable()
    {
        var a = AuthCrypto.NewToken(); var b = AuthCrypto.NewToken();
        Assert.NotEqual(a, b);
        Assert.True(a.Length >= 43);
        Assert.DoesNotContain(a, c => c is '+' or '/' or '=');
        Assert.Equal(AuthCrypto.Sha256(a), AuthCrypto.Sha256(a));
        Assert.NotEqual(a, AuthCrypto.Sha256(a));
        Assert.True(AuthCrypto.FixedTimeEquals("abc", "abc"));
        Assert.False(AuthCrypto.FixedTimeEquals("abc", "abd"));
    }

    [Fact]
    public void Lock_keys_are_stable_and_distinct()
    {
        var hex = new string('a', 64);
        Assert.Equal(AuthCrypto.LockKey(hex), AuthCrypto.LockKey(hex));
        Assert.NotEqual(AuthCrypto.LockKey(hex), AuthCrypto.LockKey(new string('b', 64)));
        var id = Guid.NewGuid();
        Assert.Equal(AuthCrypto.LockKey(id), AuthCrypto.LockKey(id));
    }
}


public class ClientIpNormalizationTests
{
    [Fact]
    public void Ipv6_addresses_in_the_same_64_prefix_share_one_key()
    {
        var a = ClientIp.Normalize(IPAddress.Parse("2001:db8:abcd:12::1"));
        var b = ClientIp.Normalize(IPAddress.Parse("2001:db8:abcd:12:ffff:eeee:dddd:cccc"));
        var other = ClientIp.Normalize(IPAddress.Parse("2001:db8:abcd:13::1"));
        Assert.Equal(a, b);
        Assert.NotEqual(a, other);
        Assert.EndsWith("/64", a);
    }

    [Fact]
    public void Ipv4_is_unchanged_and_distinct()
    {
        Assert.Equal(ClientIp.Normalize(IPAddress.Parse("10.1.2.3")), ClientIp.Normalize(IPAddress.Parse("::ffff:10.1.2.3")));
        Assert.NotEqual(ClientIp.Normalize(IPAddress.Parse("10.1.2.3")), ClientIp.Normalize(IPAddress.Parse("10.1.2.4")));
        Assert.Equal("unknown", ClientIp.Normalize(null));
    }
}

public class ProxyConfigurationTests
{
    private static IConfiguration Config(params (string, string)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Item1, v.Item2))).Build();

    [Fact]
    public void Unconfigured_proxy_is_detected()
    {
        Assert.False(ForwardedHeadersSetup.IsConfigured(Config()));
        Assert.False(ForwardedHeadersSetup.IsConfigured(Config(("Proxy:KnownNetworks:0", "geçersiz"))));
        Assert.True(ForwardedHeadersSetup.IsConfigured(Config(("Proxy:KnownNetworks:0", "172.16.0.0/12"))));
        Assert.True(ForwardedHeadersSetup.IsConfigured(Config(("Proxy:KnownProxies:0", "10.0.0.5"))));
        Assert.Contains("Production", ForwardedHeadersSetup.UnconfiguredWarning);
    }
}

public class AuthOptionDefaultsTests
{
    [Fact]
    public void Reviewer_fix_defaults()
    {
        var o = new AuthOptions();
        Assert.Equal(200, o.Otp.MaxQueuedPerIpPerHour);
        Assert.Equal(10, o.Otp.MaxQueuedPerPersonPerHour);
        Assert.Equal(1, o.Otp.MaxAlertSmsPerPersonPerDay);
        Assert.Equal(50, o.Otp.MaxWrongAttemptsPerCode);
        Assert.Equal(30, o.Refresh.ReuseToleranceSeconds);
        Assert.Equal(7, o.Refresh.LostResponseMaxDays);
        Assert.Equal(5, o.Worker.MaxAttempts);
        Assert.True(o.RateLimit.MaxConcurrent < 100 / 2, "Eşzamanlılık sınırı varsayılan Npgsql havuzunun (100) yarısından az olmalı.");
    }
}
