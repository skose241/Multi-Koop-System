using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Common.Sms;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Auth.Services;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 1B reviewer düzeltmeleri: Ö1 kilit yarışı, Ö2 bağlantı havuzu.</summary>
public sealed class AuthRaceAndPoolTests : AuthTestBase
{
    [DbFact]
    public async Task Sixty_parallel_attempts_never_exceed_the_five_failure_lock_boundary()
    {
        var (u, _) = await UserWithPin();
        var ip = NewIp();
        // 40 yanlış + 20 doğru PIN aynı anda, aynı IP, tanınmayan cihaz.
        var tasks = Enumerable.Range(0, 60).Select(i => Login(u.Tc, i % 3 == 2 ? ApiFactory.StrongPin : "000001", null, ip)).ToArray();
        var responses = await Task.WhenAll(tasks);
        Assert.DoesNotContain(responses, r => (int)r.StatusCode >= 500);
        // Doğrulamaya ulaşan yanlış deneme sayısı sınırı (5) aşamaz
        Assert.True(responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized) <= 5);
        var hash = await TcHash(u.Tc);
        Assert.True(await Db(db => db.LoginFailures.CountAsync(f => f.TcHash == hash && f.Kind == AttemptKind.Login)) <= 5);
        Assert.Equal(0, await Db(db => db.LoginFailures.CountAsync(f => f.TcHash == hash && f.IsPending))); // bekleyen kayıt kalmadı
        // Sınır dolmuşsa kilit tek ve aynı IP'den doğru PIN artık 429
        if (await Db(db => db.LoginFailures.CountAsync(f => f.TcHash == hash)) >= 5)
        {
            Assert.Equal(1, await Db(db => db.LoginLocks.CountAsync(l => l.TcHash == hash && l.Scope == LockScope.IpPair)));
            Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(u.Tc, ApiFactory.StrongPin, null, ip)).StatusCode);
        }
    }

    [DbFact]
    public async Task Correct_pin_cannot_slip_inside_the_lock_when_wrong_attempts_race_with_it()
    {
        // Eski hata: 5 yanlış kilidi doldururken eşzamanlı doğru PIN 200 alabiliyordu. Önce 4 yanlış (kilit yok), sonra 1 yanlış + çok sayıda doğru PIN eşzamanlı.
        for (var round = 0; round < 3; round++)
        {
            var (u, _) = await UserWithPin();
            var ip = NewIp();
            await WrongLogins(u.Tc, 4, _ => ip);
            var burst = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Login(u.Tc, i == 0 ? "000001" : ApiFactory.StrongPin, null, ip)));
            Assert.DoesNotContain(burst, r => (int)r.StatusCode >= 500);
            var hash = await TcHash(u.Tc);
            var failures = await Db(db => db.LoginFailures.CountAsync(f => f.TcHash == hash));
            // Her başarı kendi kaydını sildi; kalan yalnızca yanlışlar. Kilit varsa ardından doğru PIN geçemez.
            if (failures >= 5)
                Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(u.Tc, ApiFactory.StrongPin, null, ip)).StatusCode);
            Assert.True(await Db(db => db.LoginFailures.CountAsync(f => f.TcHash == hash)) <= 5);
        }
    }

    [DbFact]
    public async Task Three_hundred_concurrent_logins_never_return_500_because_of_pool_exhaustion()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 300).Select(_ => Login(ApiFactory.NewTc(), "000001", null, NewIp())));
        Assert.DoesNotContain(responses, r => (int)r.StatusCode >= 500);
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests }));
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Unauthorized);
    }
}

public sealed class AuthConcurrencyLimiterTests : AuthTestBase
{
    protected override Dictionary<string, string?>? Settings => new() { ["Auth:RateLimit:MaxConcurrent"] = "1", ["Auth:RateLimit:QueueLimit"] = "0" };

    [DbFact]
    public async Task Concurrency_limiter_rejects_the_excess_with_429_too_many_requests()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Login(ApiFactory.NewTc(), "000001", null, NewIp())));
        Assert.DoesNotContain(responses, r => (int)r.StatusCode >= 500);
        var rejected = responses.Where(r => r.StatusCode == HttpStatusCode.TooManyRequests).ToList();
        Assert.NotEmpty(rejected);
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Unauthorized);
        Assert.Equal("too_many_requests", ProblemCode(await Json(rejected[0])));
    }
}

/// <summary>Ö3 PIN geçersizleştirme: IPv6 /64 (K1) ve uyarı SMS sınırı (K7) da burada.</summary>
public sealed class AuthIpv6AndAlertTests : AuthTestBase
{
    [DbFact]
    public async Task Ipv6_addresses_in_the_same_64_prefix_share_the_ip_lock()
    {
        var (u, _) = await UserWithPin();
        var suffix = Random.Shared.Next(1, 60000).ToString("x");
        for (var i = 1; i <= 5; i++) await Login(u.Tc, "000001", null, $"2001:db8:{suffix}:1::{i}");
        // Aynı /64 içinde başka bir adres: kilitli
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(u.Tc, ApiFactory.StrongPin, null, $"2001:db8:{suffix}:1:aaaa::9")).StatusCode);
        // Başka /64: etkilenmez
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, ApiFactory.StrongPin, null, $"2001:db8:{suffix}:2::1")).StatusCode);
    }

    [DbFact]
    public async Task Sms_household_gets_at_most_one_alert_sms_per_day_and_the_rest_stay_in_app()
    {
        var (u, _) = await UserWithPin(household: true);
        await Db(async db =>
        {
            (await db.Households.SingleAsync(x => x.Id == u.HouseholdId)).NotificationChannel = NotificationChannel.Sms;
            await db.SaveChangesAsync();
            return 0;
        });
        for (var i = 0; i < 4; i++)
        {
            await Login(u.Tc, "000001", null, NewIp());
            F.Clock.Advance(TimeSpan.FromMinutes(61)); // seyreltme aralığı geçti: her tur yeni uyarı üretir
        }
        Assert.Equal(1, await Db(db => db.SmsOutbox.CountAsync(x => x.PersonId == u.PersonId)));
        Assert.Equal(3, await Db(db => db.Notifications.CountAsync(n => n.UserId == u.UserId && n.Type == "security.unrecognized_device_attempt")));
    }
}

/// <summary>Ö4: OTP doğrulama TC+IP sayacı, kod üst sınırı, kota sıfırlama.</summary>
public sealed class AuthOtpAbuseTests : AuthTestBase
{
    protected override Dictionary<string, string?>? Settings => new() { ["Auth:Otp:MaxWrongAttemptsPerCode"] = "8" };

    [DbFact]
    public async Task Wrong_otp_lock_is_identical_for_registered_and_unregistered_tc()
    {
        var u = await F.CreateUser([]);
        await F.RequestOtpCode(u);
        var unknown = ApiFactory.NewTc();
        var ipA = NewIp(); var ipB = NewIp();
        var known = new List<string>(); var unk = new List<string>();
        for (var i = 0; i < 7; i++)
            foreach (var (tc, list, ip) in new[] { (u.Tc, known, ipA), (unknown, unk, ipB) })
            {
                var r = await Post("/api/auth/otp/verify", new { nationalId = tc, code = "000000", newPin = ApiFactory.StrongPin }, ip);
                var j = await Json(r);
                list.Add($"{(int)r.StatusCode}|{j.GetProperty("code").GetString()}|{j.GetProperty("detail").GetString()}");
            }
        Assert.Equal(known, unk);
        Assert.StartsWith("429|too_many_attempts", known[5]);
    }

    [DbFact]
    public async Task Code_is_burnt_by_the_per_code_cap_only_when_many_ips_attack_it()
    {
        var u = await F.CreateUser([]);
        var code = await F.RequestOtpCode(u);
        var wrong = code == "000000" ? "000001" : "000000";
        for (var i = 0; i < 8; i++)
            await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code = wrong, newPin = ApiFactory.StrongPin }, NewIp());
        // Üst sınır (8) doldu: kod yandı, doğru kod da kabul edilmez
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code, newPin = ApiFactory.StrongPin }, NewIp())).StatusCode);
    }

    [DbFact]
    public async Task Accounting_can_reset_the_otp_quota_with_audit_and_others_cannot()
    {
        var farmer = await F.CreateUser([], withHousehold: true);
        async Task Request() { await Post("/api/auth/otp/request", new { nationalId = farmer.Tc, phone = farmer.Phone }); await F.RunJobs(); }
        for (var i = 0; i < 7; i++) await Request();
        Assert.Equal(5, await Db(db => db.SmsLog.CountAsync(s => s.PersonId == farmer.PersonId && s.Kind == SmsKind.Otp))); // günlük kota: 5
        // Yanlış kod kilidi de birikmiş olsun
        var ip = NewIp();
        for (var i = 0; i < 5; i++) await Post("/api/auth/otp/verify", new { nationalId = farmer.Tc, code = "000000", newPin = ApiFactory.StrongPin }, ip);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post("/api/auth/otp/verify", new { nationalId = farmer.Tc, code = "000000", newPin = ApiFactory.StrongPin }, ip)).StatusCode);

        var cashier = await F.CreateUser(["cashier"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await F.ClientFor(cashier.UserId).PostAsync($"/api/households/{farmer.HouseholdId}/otp-quota/reset", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await F.CreateClient().PostAsync($"/api/households/{farmer.HouseholdId}/otp-quota/reset", null)).StatusCode);

        var accountant = await F.CreateUser(["accounting"]);
        var client = F.ClientFor(accountant.UserId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/households/{Guid.NewGuid()}/otp-quota/reset", null)).StatusCode);
        var ok = await client.PostAsync($"/api/households/{farmer.HouseholdId}/otp-quota/reset", null);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        await Request(); // kota sıfırlandı: yeniden gönderilir
        Assert.Equal(6, await Db(db => db.SmsLog.CountAsync(s => s.PersonId == farmer.PersonId && s.Kind == SmsKind.Otp))); // sms_log silinmedi
        Assert.Equal(6, await Db(db => db.SmsLog.CountAsync(s => s.PersonId == farmer.PersonId))); // silinmedi, toplam artti
        // Yanlış kod kilidi de kalktı
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("/api/auth/otp/verify", new { nationalId = farmer.Tc, code = "000000", newPin = ApiFactory.StrongPin }, ip)).StatusCode);

        // Audit: kim, hangi hane adına
        var audit = await Db(db => db.AuditLogs.Where(a => a.Operation == "ResetOtpQuotaCommand" && a.Success).OrderByDescending(a => a.OccurredAt).FirstAsync());
        Assert.Equal(accountant.UserId, audit.ActorUserId);
        Assert.Equal(farmer.HouseholdId, audit.OnBehalfOfHouseholdId);
    }
}

/// <summary>Ö5 refresh tolerans penceresi ve seyreltme.</summary>
public sealed class AuthRefreshToleranceTests : AuthTestBase
{
    [DbFact]
    public async Task Reused_token_within_tolerance_gets_an_equivalent_valid_session_and_is_not_theft()
    {
        var (u, first) = await UserWithPin();
        var second = await Tokens(await Refresh(first.RefreshToken)); // ilk yanıt (örn. istemci almadı)
        var replay = await Tokens(await Refresh(first.RefreshToken)); // yeniden deneme: tolerans içinde
        Assert.NotEqual(second.RefreshToken, replay.RefreshToken);
        // Her iki belirteç de geçerli (zincir iptal edilmedi, çalınma yok)
        var a = await Tokens(await Refresh(second.RefreshToken));
        var b = await Tokens(await Refresh(replay.RefreshToken));
        Assert.NotNull(a.RefreshToken); Assert.NotNull(b.RefreshToken);
        Assert.Equal(0, await AuditCount("TokenTheftDetected", u.UserId));
        Assert.Equal(0, await Db(db => db.Notifications.CountAsync(n => n.UserId == u.UserId && n.Type == "security.session_theft_suspected")));
    }

    [DbFact]
    public async Task Concurrent_refresh_with_the_same_token_all_succeed()
    {
        var (u, first) = await UserWithPin();
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Refresh(first.RefreshToken)));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var tokens = await Task.WhenAll(responses.Select(Tokens));
        Assert.Equal(4, tokens.Select(t => t.RefreshToken).Distinct().Count());
        Assert.Equal(0, await Db(db => db.Notifications.CountAsync(n => n.UserId == u.UserId && n.Type == "security.session_theft_suspected")));
        Assert.Equal(HttpStatusCode.OK, (await Refresh(tokens[0].RefreshToken)).StatusCode); // oturum yaşıyor
    }

    [DbFact]
    public async Task Reuse_after_a_successor_was_used_is_theft_outside_the_tolerance_or_replay_limit()
    {
        var (u, first) = await UserWithPin();
        var next = await Tokens(await Refresh(first.RefreshToken));
        for (var i = 0; i < 3; i++) await Tokens(await Refresh(first.RefreshToken)); // 3 kardeş (üst sınır)
        await Tokens(await Refresh(next.RefreshToken)); // yerine verilen kullanıldı
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(first.RefreshToken)).StatusCode); // 4. yeniden oynatma: çalınma
        Assert.Equal(1, await AuditCount("TokenTheftDetected", u.UserId));

        var (v, s2) = await UserWithPin();
        await Tokens(await Refresh((await Tokens(await Refresh(s2.RefreshToken))).RefreshToken));
        F.Clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(s2.RefreshToken)).StatusCode); // tolerans dışı
        Assert.Equal(1, await TheftNotifications(v.UserId));
    }

    private Task<int> TokenVersion(Guid userId) => Db(db => db.Users.Where(x => x.Id == userId).Select(x => x.TokenVersion).SingleAsync());

    private Task<int> TheftNotifications(Guid userId) =>
        Db(db => db.Notifications.CountAsync(n => n.UserId == userId && n.Type == "security.session_theft_suspected"));

    [DbFact]
    public async Task Lost_response_is_recovered_long_after_the_tolerance_even_repeatedly()
    {
        var (u, first) = await UserWithPin();
        await Tokens(await Refresh(first.RefreshToken)); // yanıt telefona ulaşmadı
        F.Clock.Advance(TimeSpan.FromHours(5));
        await Tokens(await Refresh(first.RefreshToken)); // bu yanıt da kayboldu
        F.Clock.Advance(TimeSpan.FromDays(2));
        var recovered = await Tokens(await Refresh(first.RefreshToken));

        await Tokens(await Refresh(recovered.RefreshToken));
        Assert.Equal(0, await AuditCount("TokenTheftDetected", u.UserId));
        Assert.Equal(0, await TheftNotifications(u.UserId));
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, ApiFactory.StrongPin, first.DeviceToken)).StatusCode);
        // Cihaz hâlâ tanınıyor
        var hash = AuthCrypto.Sha256(first.DeviceToken!);
        Assert.Null(await Db(db => db.TrustedDevices.Where(d => d.TokenHash == hash).Select(d => d.RevokedAt).SingleAsync()));
    }

    [DbFact]
    public async Task Lost_response_is_still_recovered_just_before_the_upper_limit()
    {
        var (u, first) = await UserWithPin();
        await Tokens(await Refresh(first.RefreshToken)); // yanıt telefona ulaşmadı
        F.Clock.Advance(TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1));
        await Tokens(await Refresh(first.RefreshToken));
        Assert.Equal(0, await AuditCount("TokenTheftDetected", u.UserId));
    }

    [DbFact]
    public async Task Lost_response_beyond_the_upper_limit_is_rejected_silently_not_as_theft()
    {
        var (u, first) = await UserWithPin();
        var version = await TokenVersion(u.UserId);
        await Tokens(await Refresh(first.RefreshToken)); // yanıt telefona ulaşmadı
        F.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(first.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(first.RefreshToken)).StatusCode); // tekrar da reddedilir
        Assert.Equal(0, await AuditCount("TokenTheftDetected", u.UserId));
        Assert.Equal(0, await TheftNotifications(u.UserId));
        Assert.Equal(version, await TokenVersion(u.UserId));
        // Cihaz tanınmaya devam eder; kişi PIN ile yeniden girer
        var hash = AuthCrypto.Sha256(first.DeviceToken!);
        Assert.Null(await Db(db => db.TrustedDevices.Where(d => d.TokenHash == hash).Select(d => d.RevokedAt).SingleAsync()));
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, ApiFactory.StrongPin, first.DeviceToken)).StatusCode);
    }

    [DbFact]
    public async Task Replays_beyond_the_limit_replace_unused_successors_instead_of_theft()
    {
        var (u, first) = await UserWithPin();
        for (var i = 0; i < 5; i++) await Tokens(await Refresh(first.RefreshToken)); // 1 rotasyon + 3 kardeş + sınır aşımı
        Assert.Equal(1, await Db(db => db.RefreshTokens.CountAsync(t => t.UserId == u.UserId && t.UsedAt == null && t.RevokedAt == null)));
        Assert.Equal(0, await AuditCount("TokenTheftDetected", u.UserId));
    }

    [DbFact]
    public async Task Stolen_old_token_is_detected_when_the_owner_comes_back()
    {
        var (u, first) = await UserWithPin();
        var version = await TokenVersion(u.UserId);
        var owner = await Tokens(await Refresh(first.RefreshToken)); // sahibin telefonundaki güncel belirteç
        F.Clock.Advance(TimeSpan.FromMinutes(10));
        var attacker = await Tokens(await Refresh(first.RefreshToken)); // çalınmış eski belirteç
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(owner.RefreshToken)).StatusCode);
        // Saldırganın oturumu da hemen biter; sahip uyarılır. (Erişim belirteci sürümle kesilir; JWT ömrü gerçek saatle doğrulandığından uçtan sınanmaz.)
        Assert.Equal(version + 1, await TokenVersion(u.UserId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(attacker.RefreshToken)).StatusCode);
        Assert.Equal(1, await AuditCount("TokenTheftDetected", u.UserId));
        Assert.Equal(1, await TheftNotifications(u.UserId));
    }

    [DbFact]
    public async Task Old_token_cannot_reopen_a_session_after_logout()
    {
        var (u, first) = await UserWithPin();
        var current = await Tokens(await Refresh(first.RefreshToken));
        Assert.Equal(HttpStatusCode.NoContent, (await Post("/api/auth/logout", new { refreshToken = current.RefreshToken })).StatusCode);
        F.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(first.RefreshToken)).StatusCode);
        Assert.Equal(0, await Db(db => db.RefreshTokens.CountAsync(t => t.UserId == u.UserId && t.RevokedAt == null)));
        Assert.Equal(0, await TheftNotifications(u.UserId));
    }

    [DbFact]
    public async Task Superseded_token_after_logout_is_rejected_without_a_theft_alarm()
    {
        var (u, first) = await UserWithPin();
        var lost = await Tokens(await Refresh(first.RefreshToken));
        F.Clock.Advance(TimeSpan.FromMinutes(5));
        var current = await Tokens(await Refresh(first.RefreshToken)); // `lost` yerine verildi
        await Post("/api/auth/logout", new { refreshToken = current.RefreshToken });
        var version = await TokenVersion(u.UserId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(lost.RefreshToken)).StatusCode);
        Assert.Equal(version, await TokenVersion(u.UserId));
        Assert.Equal(0, await TheftNotifications(u.UserId));
    }

    [DbFact]
    public async Task Logout_racing_with_refresh_leaves_no_open_session()
    {
        for (var i = 0; i < 5; i++)
        {
            var (u, first) = await UserWithPin();
            await Task.WhenAll(Refresh(first.RefreshToken), Post("/api/auth/logout", new { refreshToken = first.RefreshToken }));
            Assert.Equal(0, await Db(db => db.RefreshTokens.CountAsync(t => t.UserId == u.UserId && t.RevokedAt == null)));
        }
    }

    [DbFact]
    public async Task Theft_notifications_are_diluted_to_one_per_hour_per_user()
    {
        var (u, first) = await UserWithPin();
        await RotateTwice(first);
        F.Clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(first.RefreshToken)).StatusCode);
        // Yeniden giriş, yeniden çalınma (aynı saat içinde)
        var s2 = await Tokens(await Login(u.Tc, ApiFactory.StrongPin));
        await RotateTwice(s2);
        F.Clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(s2.RefreshToken)).StatusCode);
        Assert.Equal(2, await AuditCount("TokenTheftDetected", u.UserId));
        Assert.Equal(1, await Db(db => db.Notifications.CountAsync(n => n.UserId == u.UserId && n.Type == "security.session_theft_suspected")));
        // Bir saat sonra yeniden bildirim
        var s3 = await Tokens(await Login(u.Tc, ApiFactory.StrongPin));
        await RotateTwice(s3);
        F.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(s3.RefreshToken)).StatusCode);
        Assert.Equal(2, await Db(db => db.Notifications.CountAsync(n => n.UserId == u.UserId && n.Type == "security.session_theft_suspected")));
    }

    /// <summary>İki yenileme: ilk belirtecin yerine verilen belirteç de kullanılmış olur.</summary>
    private async Task RotateTwice(ApiFactory.TokenBody session) =>
        await Tokens(await Refresh((await Tokens(await Refresh(session.RefreshToken))).RefreshToken));
}

/// <summary>Ö7: OTP isteği kuyruğu sınırları ve yanıt eşitliği. (IP'ler rastgele: önceki koşulardan kalan saatlik kuyruk satırlarıyla çakışmasın.)</summary>
internal static class UniqueIp
{
    public static string Next() => $"2001:db8:{Random.Shared.Next(1, 65000):x}:{Random.Shared.Next(1, 65000):x}::1";
}

public sealed class AuthOtpQueueLimitTests : AuthTestBase
{
    [DbFact]
    public async Task Ip_limit_is_loose_but_person_limit_caps_the_queue_and_responses_stay_identical()
    {
        var ip = UniqueIp.Next();
        var bodies = new List<string>();
        // Aynı IP'den 25 farklı kişi: eski sınır (20) aşılsa da hepsi kuyruğa girer
        for (var i = 0; i < 25; i++)
            bodies.Add(await (await Post("/api/auth/otp/request", new { nationalId = ApiFactory.NewTc(), phone = ApiFactory.NewPhone() }, ip)).Content.ReadAsStringAsync());
        var ipHash = await F.WithDb((_, p) => Task.FromResult(p.Hash("ip:" + MultiKoop.Api.Common.Security.ClientIp.Normalize(System.Net.IPAddress.Parse(ip)))));
        Assert.Equal(25, await Db(db => db.OtpRequestJobs.CountAsync(j => j.IpHash == ipHash)));

        // Aynı TC + telefon: saatte en çok 10 iş (kişi bazlı asıl sınır)
        var tc = ApiFactory.NewTc(); var phone = ApiFactory.NewPhone();
        for (var i = 0; i < 14; i++)
            bodies.Add(await (await Post("/api/auth/otp/request", new { nationalId = tc, phone })).Content.ReadAsStringAsync());
        var tcHash = await TcHash(tc);
        Assert.Equal(10, await Db(db => db.OtpRequestJobs.CountAsync(j => j.TcHash == tcHash)));
        Assert.Single(bodies.Distinct()); // sınır aşılsa da yanıt aynı
    }
}

public sealed class AuthIpQueueCapTests : AuthTestBase
{
    protected override Dictionary<string, string?>? Settings => new() { ["Auth:Otp:MaxQueuedPerIpPerHour"] = "3" };

    [DbFact]
    public async Task Ip_limit_is_configurable()
    {
        var ip = UniqueIp.Next();
        for (var i = 0; i < 6; i++) await Post("/api/auth/otp/request", new { nationalId = ApiFactory.NewTc(), phone = ApiFactory.NewPhone() }, ip);
        var ipHash = await F.WithDb((_, p) => Task.FromResult(p.Hash("ip:" + MultiKoop.Api.Common.Security.ClientIp.Normalize(System.Net.IPAddress.Parse(ip)))));
        Assert.Equal(3, await Db(db => db.OtpRequestJobs.CountAsync(j => j.IpHash == ipHash)));
    }
}

/// <summary>Ö6: SKIP LOCKED, iş başına kapsam, deneme sayacı, zehirli iş; K3 temizlik.</summary>
public sealed class AuthQueueTests : AuthTestBase
{
    private sealed class ToggleSender(CapturingSmsSender inner) : ISmsSender
    {
        public bool Fail;
        public CapturingSmsSender Inner => inner;
        public Task SendAsync(SmsMessage m, CancellationToken ct) => Fail && m.Kind == SmsKind.Alert ? throw new InvalidOperationException("sağlayıcı hatası") : inner.SendAsync(m, ct);
    }

    private ToggleSender Sender => (ToggleSender)F.Services.GetRequiredService<ISmsSender>();

    protected override Dictionary<string, string?>? Settings => new() { ["Auth:Worker:RetryBackoffSeconds"] = "30", ["Auth:Worker:MaxAttempts"] = "3" };
    protected override Action<IServiceCollection>? Services => s =>
    {
        s.AddSingleton<ISmsSender>(_ => new ToggleSender(new CapturingSmsSender()));
        s.AddSingleton(sp => sp.GetRequiredService<ISmsSender>() as ToggleSender ?? throw new InvalidOperationException());
    };

    private async Task<SmsOutboxItem[]> Enqueue(int count, Guid personId)
    {
        var items = Enumerable.Range(0, count).Select(i => new SmsOutboxItem
        {
            Id = Guid.CreateVersion7(), PersonId = personId, Type = "test", Text = $"Test: uyarı {i}", CreatedAt = DateTimeOffset.UtcNow.AddSeconds(i - count),
        }).ToArray();
        await Db(async db => { db.SmsOutbox.AddRange(items); await db.SaveChangesAsync(); return 0; });
        return items;
    }

    [DbFact]
    public async Task Parallel_processors_never_take_the_same_job_twice()
    {
        // 12 farklı kişiye 1'er OTP isteği; 4 işleyici aynı anda: her kişi tam 1 SMS alır (SKIP LOCKED)
        var users = new List<ApiFactory.TestUser>();
        for (var i = 0; i < 12; i++) users.Add(await F.CreateUser([]));
        foreach (var u in users)
            await Post("/api/auth/otp/request", new { nationalId = u.Tc, phone = u.Phone });
        Sender.Inner.Clear();
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => F.RunJobs()));
        var phones = users.Select(x => MultiKoop.Api.Common.Security.PhoneNumber.TryNormalize(x.Phone, out var p) ? p : "").ToHashSet();
        Assert.Equal(12, Sender.Inner.Messages.Count(m => m.Kind == SmsKind.Otp && phones.Contains(m.PhoneE164)));
        foreach (var u in users)
            Assert.Equal(1, await Db(db => db.OtpCodes.CountAsync(c => c.UserId == u.UserId)));
    }

    [DbFact]
    public async Task Failing_alert_sms_is_retried_with_backoff_then_marked_failed_and_never_blocks_the_queue()
    {
        var bad = await F.CreateUser([]);
        var good = await F.CreateUser([]);
        var badItem = (await Enqueue(1, bad.PersonId))[0];
        Sender.Fail = true;
        Sender.Inner.Clear();
        await F.RunJobs();
        var after1 = await Db(db => db.SmsOutbox.SingleAsync(x => x.Id == badItem.Id));
        Assert.Equal(1, after1.Attempts);
        Assert.Null(after1.ProcessedAt); Assert.Null(after1.FailedAt); Assert.NotNull(after1.NextAttemptAt);

        // Kuyruğun arkasındaki sağlıklı iş (başka kişi) bu arada gönderilir: zehirli iş kuyruğu kilitlemez
        Sender.Fail = false;
        var goodItem = (await Enqueue(1, good.PersonId))[0];
        await F.RunJobs();
        Assert.NotNull(await Db(db => db.SmsOutbox.Where(x => x.Id == goodItem.Id).Select(x => x.ProcessedAt).SingleAsync()));
        Assert.Equal(1, (await Db(db => db.SmsOutbox.SingleAsync(x => x.Id == badItem.Id))).Attempts); // bekleme süresi dolmadı: yeniden alınmadı

        // Bekleme sonrası hâlâ hatalıysa tekrar denenir, üst sınırda "başarısız" işaretlenir
        Sender.Fail = true;
        F.Clock.Advance(TimeSpan.FromSeconds(31)); await F.RunJobs();
        F.Clock.Advance(TimeSpan.FromSeconds(100)); await F.RunJobs();
        var failed = await Db(db => db.SmsOutbox.SingleAsync(x => x.Id == badItem.Id));
        Assert.Equal(3, failed.Attempts);
        Assert.NotNull(failed.FailedAt);
        F.Clock.Advance(TimeSpan.FromHours(1)); await F.RunJobs();
        Assert.Equal(3, (await Db(db => db.SmsOutbox.SingleAsync(x => x.Id == badItem.Id))).Attempts); // bir daha alınmadı
    }

    [DbFact]
    public async Task Failing_alert_sms_is_sent_on_retry_once_the_provider_recovers()
    {
        var u = await F.CreateUser([]);
        var item = (await Enqueue(1, u.PersonId))[0];
        Sender.Fail = true;
        await F.RunJobs();
        Sender.Fail = false;
        Sender.Inner.Clear();
        F.Clock.Advance(TimeSpan.FromSeconds(31));
        await F.RunJobs();
        // Ortak kuyrukta başka testlerden kalan işler de işlenir; yalnızca bu kullanıcının telefonuna giden uyarıya bakılır.
        var phone = PhoneNumber.TryNormalize(u.Phone, out var e164) ? e164 : u.Phone;
        Assert.Single(Sender.Inner.Messages, m => m.Kind == SmsKind.Alert && m.PhoneE164 == phone);
        var row = await Db(db => db.SmsOutbox.SingleAsync(x => x.Id == item.Id));
        Assert.NotNull(row.ProcessedAt);
        Assert.Equal(1, row.Attempts);
    }

    [DbFact]
    public async Task Cleanup_removes_old_devices_locks_failures_and_notifications_but_never_audit_rows()
    {
        var u = await F.CreateUser([]);
        var now = DateTimeOffset.UtcNow;
        var oldDevice = Guid.CreateVersion7(); var freshDevice = Guid.CreateVersion7(); var staleDevice = Guid.CreateVersion7();
        await Db(async db =>
        {
            db.TrustedDevices.AddRange(
                new TrustedDevice { Id = oldDevice, UserId = u.UserId, TokenHash = Guid.NewGuid().ToString("N"), CreatedAt = now.AddDays(-200), LastSeenAt = now.AddDays(-100), RevokedAt = now.AddDays(-60), RevokeReason = "logout" },
                new TrustedDevice { Id = freshDevice, UserId = u.UserId, TokenHash = Guid.NewGuid().ToString("N"), CreatedAt = now, LastSeenAt = now },
                new TrustedDevice { Id = staleDevice, UserId = u.UserId, TokenHash = Guid.NewGuid().ToString("N"), CreatedAt = now.AddDays(-400), LastSeenAt = now.AddDays(-300) });
            db.LoginLocks.Add(new LoginLock { Id = Guid.CreateVersion7(), Scope = LockScope.Tc, TcHash = "x-old", LockedAt = now.AddDays(-20), LockedUntil = now.AddDays(-20).AddHours(1) });
            db.LoginFailures.Add(new LoginFailure { Id = Guid.CreateVersion7(), Kind = AttemptKind.Login, TcHash = "x-old", IpHash = "y", OccurredAt = now.AddDays(-5) });
            db.Notifications.AddRange(
                new MultiKoop.Api.Modules.Notifications.Notification { Id = Guid.CreateVersion7(), UserId = u.UserId, Type = "t", Title = "t", Body = "b", CreatedAt = now.AddDays(-100), ReadAt = now.AddDays(-99) },
                new MultiKoop.Api.Modules.Notifications.Notification { Id = Guid.CreateVersion7(), UserId = u.UserId, Type = "t", Title = "t", Body = "b", CreatedAt = now.AddDays(-200) },
                new MultiKoop.Api.Modules.Notifications.Notification { Id = Guid.CreateVersion7(), UserId = u.UserId, Type = "keep", Title = "t", Body = "b", CreatedAt = now.AddDays(-2) });
            await db.SaveChangesAsync();
            return 0;
        });
        var auditBefore = await Db(db => db.AuditLogs.CountAsync());
        using (var scope = F.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<IAuthJobProcessor>().Cleanup(CancellationToken.None);

        Assert.False(await Db(db => db.TrustedDevices.AnyAsync(d => d.Id == oldDevice)));
        Assert.False(await Db(db => db.TrustedDevices.AnyAsync(d => d.Id == staleDevice)));
        Assert.True(await Db(db => db.TrustedDevices.AnyAsync(d => d.Id == freshDevice)));
        Assert.False(await Db(db => db.LoginLocks.AnyAsync(l => l.TcHash == "x-old")));
        Assert.False(await Db(db => db.LoginFailures.AnyAsync(l => l.TcHash == "x-old")));
        Assert.Equal(1, await Db(db => db.Notifications.CountAsync(n => n.UserId == u.UserId)));
        Assert.True(await Db(db => db.AuditLogs.CountAsync()) >= auditBefore); // audit'e dokunulmaz
    }
}

/// <summary>Reviewer turu: iptal edilmiş istek token'ı bekleyen satır sızdırmaz; kritik uyarılar SMS kotasından muaf.</summary>
public sealed class AuthGuardCancellationAndCriticalAlertTests : AuthTestBase
{
    [DbFact]
    public async Task Release_and_confirm_with_a_cancelled_token_leave_no_pending_rows()
    {
        var guard = F.Services.GetRequiredService<ILoginGuard>();
        var tc = ApiFactory.NewTc();
        var tcHash = await TcHash(tc);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var ip = await F.WithDb((_, p) => Task.FromResult(p.Hash("ip:x")));
        var a = (await guard.Reserve(AttemptKind.Login, tcHash, ip, CancellationToken.None))!.Value;
        await guard.Release(a, cancelled.Token); // doğru PIN sonrası istemci koptu
        var b = (await guard.Reserve(AttemptKind.Login, tcHash, ip, CancellationToken.None))!.Value;
        await guard.ConfirmLoginFailure(b, tcHash, ip, null, cancelled.Token);
        var c = (await guard.Reserve(AttemptKind.Otp, tcHash, ip, CancellationToken.None))!.Value;
        await guard.ConfirmOtpFailure(c, tcHash, ip, null, cancelled.Token);

        Assert.Equal(0, await Db(db => db.LoginFailures.CountAsync(f => f.TcHash == tcHash && f.IsPending)));
        Assert.Equal(2, await Db(db => db.LoginFailures.CountAsync(f => f.TcHash == tcHash))); // yalnızca onaylanan iki hata kaldı
    }

    [DbFact]
    public async Task Critical_alerts_bypass_the_daily_alert_sms_limit_but_a_second_device_alert_stays_in_app()
    {
        var (u, _) = await UserWithPin(household: true);
        await Db(async db =>
        {
            (await db.Households.SingleAsync(x => x.Id == u.HouseholdId)).NotificationChannel = NotificationChannel.Sms;
            await db.SaveChangesAsync();
            return 0;
        });
        await F.WithDb(async (db, _) =>
        {
            var n = new SecurityNotifier(db, F.Clock, 1);
            await n.Notify(u.UserId, u.PersonId, MultiKoop.Api.Modules.Notifications.NotificationTypes.UnrecognizedDeviceAttempt, "t", "b", default);
            await db.SaveChangesAsync();
            await n.Notify(u.UserId, u.PersonId, MultiKoop.Api.Modules.Notifications.NotificationTypes.PinInvalidated, "t", "b", default);
            await n.Notify(u.UserId, u.PersonId, MultiKoop.Api.Modules.Notifications.NotificationTypes.SessionTheftSuspected, "t", "b", default);
            await db.SaveChangesAsync();
            await n.Notify(u.UserId, u.PersonId, MultiKoop.Api.Modules.Notifications.NotificationTypes.UnrecognizedDeviceAttempt, "t", "b", default);
            await db.SaveChangesAsync();
        });
        var types = await Db(db => db.SmsOutbox.Where(x => x.PersonId == u.PersonId).Select(x => x.Type).ToListAsync());
        Assert.Equal(3, types.Count); // cihaz uyarısı + PIN geçersiz + çalınma
        Assert.Contains("security.pin_invalidated", types);
        Assert.Contains("security.session_theft_suspected", types);
        Assert.Equal(1, await Db(db => db.Notifications.CountAsync(n => n.UserId == u.UserId && n.Type == "security.unrecognized_device_attempt")));

        // Gönderim tarafı: kritik olanlar kota yüzünden atlanmaz
        F.Sms.Clear();
        await F.RunJobs();
        var phone = MultiKoop.Api.Common.Security.PhoneNumber.TryNormalize(u.Phone, out var p) ? p : "";
        Assert.Equal(3, F.Sms.Messages.Count(m => m.Kind == SmsKind.Alert && m.PhoneE164 == phone));
    }
}
