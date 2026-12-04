using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Auth.Services;

namespace MultiKoop.IntegrationTests;

/// <summary>Kilit kuralları, tanınan cihaz, uyarı, PIN geçersizleşmesi, eşzamanlılık.</summary>
public sealed class AuthLockTests : AuthTestBase
{
    [DbFact]
    public async Task Ip_pair_locks_after_five_wrong_attempts_even_for_the_correct_pin_and_other_ips_are_unaffected()
    {
        var (u, _) = await UserWithPin();
        var ip = NewIp();
        var codes = await WrongLogins(u.Tc, 5, _ => ip);
        Assert.All(codes, c => Assert.Equal(HttpStatusCode.Unauthorized, c));
        var locked = await Login(u.Tc, ApiFactory.StrongPin, null, ip); // doğru PIN bile 429
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.Equal("too_many_attempts", ProblemCode(await Json(locked)));
        // Başka IP'den doğru PIN çalışır (TC+IP kilidi yalnızca o IP için)
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, ApiFactory.StrongPin, null, NewIp())).StatusCode);
        // Başka TC aynı IP'den etkilenmez
        var (other, _) = await UserWithPin();
        Assert.Equal(HttpStatusCode.OK, (await Login(other.Tc, ApiFactory.StrongPin, null, ip)).StatusCode);
    }

    [DbFact]
    public async Task Lock_and_failure_responses_are_identical_for_registered_and_unregistered_tc()
    {
        var (u, _) = await UserWithPin();
        var unknown = ApiFactory.NewTc();
        var ipA = NewIp(); var ipB = NewIp();
        var known = new List<(HttpStatusCode, string)>(); var unk = new List<(HttpStatusCode, string)>();
        for (var i = 0; i < 7; i++)
        {
            foreach (var (tc, list, ip) in new[] { (u.Tc, known, ipA), (unknown, unk, ipB) })
            {
                var r = await Login(tc, "000001", null, ip);
                var j = await Json(r);
                list.Add((r.StatusCode, j.GetProperty("code").GetString() + "|" + j.GetProperty("detail").GetString()));
            }
        }
        Assert.Equal(known, unk);
        Assert.Equal(HttpStatusCode.TooManyRequests, known[5].Item1);
        Assert.Equal(HttpStatusCode.Unauthorized, known[4].Item1);
    }

    [DbFact]
    public async Task Exactly_five_failures_are_counted_under_concurrent_wrong_attempts_and_nothing_returns_500()
    {
        var (u, _) = await UserWithPin();
        var ip = NewIp();
        var tasks = Enumerable.Range(0, 24).Select(_ => Login(u.Tc, "000001", null, ip)).ToArray();
        var responses = await Task.WhenAll(tasks);
        Assert.DoesNotContain(responses, r => (int)r.StatusCode >= 500);
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));
        Assert.Equal(19, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        var hash = await TcHash(u.Tc);
        Assert.Equal(5, await Db(db => db.LoginFailures.CountAsync(f => f.TcHash == hash)));
        Assert.Equal(1, await Db(db => db.LoginLocks.CountAsync(l => l.TcHash == hash && l.Scope == LockScope.IpPair)));
    }

    [DbFact]
    public async Task Concurrent_wrong_otp_codes_burn_the_code_with_exact_attempt_count()
    {
        var u = await F.CreateUser([]);
        var code = await F.RequestOtpCode(u);
        var wrong = code == "000000" ? "000001" : "000000";
        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ =>
            Post("/api/auth/otp/verify", new { nationalId = u.Tc, code = wrong, newPin = ApiFactory.StrongPin })));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        Assert.Equal(5, await Db(db => db.OtpCodes.Where(o => o.UserId == u.UserId).Select(o => o.FailedAttempts).SingleAsync()));
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code, newPin = ApiFactory.StrongPin })).StatusCode);
    }

    [DbFact]
    public async Task Recognized_device_is_not_locked_while_unrecognized_ones_are()
    {
        var (u, session) = await UserWithPin();
        var ip = NewIp();
        await WrongLogins(u.Tc, 5, _ => ip); // tanınmayan cihaz: IP kilitlendi
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(u.Tc, ApiFactory.StrongPin, null, ip)).StatusCode);
        // Tanınan cihaz aynı IP'den kilitlenmeden girer
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, ApiFactory.StrongPin, session.DeviceToken, ip)).StatusCode);
        // Başka kullanıcının cihaz belirteci bu hesabı tanımaz (kilit uygulanır)
        var (other, otherSession) = await UserWithPin();
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(u.Tc, ApiFactory.StrongPin, otherSession.DeviceToken, ip)).StatusCode);
        _ = other;
    }

    [DbFact]
    public async Task Recognized_device_wrong_pins_neither_lock_nor_count_but_safety_net_demotes_the_device()
    {
        var (u, session) = await UserWithPin();
        var ip = NewIp();
        var hash = await TcHash(u.Tc);
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Tc, "000001", session.DeviceToken, ip)).StatusCode);
        Assert.Equal(0, await Db(db => db.LoginFailures.CountAsync(f => f.TcHash == hash))); // kilit sayacına yazılmadı
        Assert.Equal(0, await Db(db => db.LoginLocks.CountAsync(l => l.TcHash == hash)));
        var devHash = AuthCrypto.Sha256(session.DeviceToken!);
        var dev = await Db(db => db.TrustedDevices.SingleAsync(d => d.TokenHash == devHash));
        Assert.NotNull(dev.RevokedAt);
        Assert.Equal("too_many_failures", dev.RevokeReason);

        // Cihaz artık tanınmıyor: doğru PIN ile giriş yeni cihaz olarak (cihaz belirteci yeniden verilir)
        var again = await Tokens(await Login(u.Tc, ApiFactory.StrongPin, session.DeviceToken, ip));
        Assert.NotNull(again.DeviceToken);
        Assert.NotEqual(session.DeviceToken, again.DeviceToken);
        // ve artık tanınmayan cihaz gibi kilitlenebilir
        var codes = await WrongLogins(u.Tc, 5, _ => ip, session.DeviceToken);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(u.Tc, "000001", session.DeviceToken, ip)).StatusCode);
        _ = codes;
    }

    [DbFact]
    public async Task Alert_is_created_once_per_hour_for_unrecognized_failures_and_not_for_recognized_device()
    {
        var (u, session) = await UserWithPin();
        await Login(u.Tc, "000001", session.DeviceToken); // tanınan cihaz: uyarı yok
        Assert.Equal(0, await Db(db => db.Notifications.CountAsync(n => n.UserId == u.UserId)));
        await WrongLogins(u.Tc, 4, _ => NewIp());
        Assert.Equal(1, await Db(db => db.Notifications.CountAsync(n => n.UserId == u.UserId && n.Type == "security.unrecognized_device_attempt")));
        // Kayıtsız TC için bildirim üretilmez
        await WrongLogins(ApiFactory.NewTc(), 2);
    }

    [DbFact]
    public async Task Alert_is_sent_again_after_the_dilution_interval()
    {
        var (u, _) = await UserWithPin();
        await Login(u.Tc, "000001", null, NewIp());
        F.Clock.Advance(TimeSpan.FromMinutes(61));
        await Login(u.Tc, "000001", null, NewIp());
        await Login(u.Tc, "000001", null, NewIp());
        Assert.Equal(2, await Db(db => db.Notifications.CountAsync(n => n.UserId == u.UserId)));
    }

    [DbFact]
    public async Task Wide_limit_locks_tc_for_all_unrecognized_ips_and_three_consecutive_locks_invalidate_the_pin()
    {
        var (u, session) = await UserWithPin();
        var hash = await TcHash(u.Tc);
        for (var round = 1; round <= 3; round++)
        {
            var codes = await WrongLogins(u.Tc, 30, _ => NewIp()); // her biri farklı IP: TC+IP kilidi devreye girmez
            Assert.All(codes, c => Assert.Equal(HttpStatusCode.Unauthorized, c));
            // TC kilitli: yeni bir IP'den doğru PIN bile reddedilir
            Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(u.Tc, ApiFactory.StrongPin, null, NewIp())).StatusCode);
            Assert.Equal(round, await Db(db => db.LoginLocks.CountAsync(l => l.TcHash == hash && l.Scope == LockScope.Tc)));
            if (round < 3) Assert.NotNull(await Db(db => db.Users.Where(x => x.Id == u.UserId).Select(x => x.PinHash).SingleAsync()));
            F.Clock.Advance(TimeSpan.FromMinutes(61));
        }
        // Başarılı girişin bulunmadığı 3. dolum: PIN geçersiz
        Assert.Null(await Db(db => db.Users.Where(x => x.Id == u.UserId).Select(x => x.PinHash).SingleAsync()));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Tc, ApiFactory.StrongPin, null, NewIp())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Tc, ApiFactory.StrongPin, session.DeviceToken, NewIp())).StatusCode); // tanınan cihaz da PIN'le giremez
        Assert.True(await Db(db => db.AuditLogs.AnyAsync(a => a.Operation == "PinInvalidated")));
        Assert.True(await Db(db => db.AuditLogs.AnyAsync(a => a.Operation == "LoginLockApplied")));
        Assert.True(await Db(db => db.Notifications.AnyAsync(n => n.UserId == u.UserId && n.Type == "security.pin_invalidated")));

        // Yalnızca OTP ile yeni PIN
        await F.ActivateWithPin(u, "486213");
        // (saat ileri alındığı için erişim belirteci yerine PIN girişi ile doğrulanır)
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, "486213", null, NewIp())).StatusCode);
    }

    [DbFact]
    public async Task Wide_tc_lock_does_not_lock_the_recognized_device()
    {
        var (u, session) = await UserWithPin();
        await WrongLogins(u.Tc, 30, _ => NewIp());
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(u.Tc, ApiFactory.StrongPin, null, NewIp())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, ApiFactory.StrongPin, session.DeviceToken, NewIp())).StatusCode);
    }

    [DbFact]
    public async Task Successful_login_between_wide_locks_resets_the_consecutive_count()
    {
        var (u, _) = await UserWithPin();
        for (var round = 1; round <= 2; round++)
        {
            await WrongLogins(u.Tc, 30, _ => NewIp());
            F.Clock.Advance(TimeSpan.FromMinutes(61));
        }
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, ApiFactory.StrongPin, null, NewIp())).StatusCode); // arada başarılı giriş
        await WrongLogins(u.Tc, 30, _ => NewIp());                                                         // 3. dolum, ama art arda değil
        Assert.NotNull(await Db(db => db.Users.Where(x => x.Id == u.UserId).Select(x => x.PinHash).SingleAsync()));
    }

    [DbFact]
    public async Task Ip_lock_expires_after_fifteen_minutes()
    {
        var (u, _) = await UserWithPin();
        var ip = NewIp();
        await WrongLogins(u.Tc, 5, _ => ip);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(u.Tc, ApiFactory.StrongPin, null, ip)).StatusCode);
        F.Clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(u.Tc, ApiFactory.StrongPin, null, ip)).StatusCode);
        F.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, ApiFactory.StrongPin, null, ip)).StatusCode);
    }
}
