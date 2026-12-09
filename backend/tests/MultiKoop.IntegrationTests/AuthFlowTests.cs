using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Uçtan uca akışlar, OTP kuralları, numaralandırma, PIN değişimi, çerez modu.</summary>
public sealed class AuthFlowTests : AuthTestBase
{
    [DbFact]
    public async Task First_login_pin_login_refresh_logout_end_to_end()
    {
        var u = await F.CreateUser([], withHousehold: true, status: UserStatus.NotActivated);

        // 1) OTP iste (SMS kuyruktan gider) -> 2) kod + PIN -> giriş yapılmış sayılır, hesap Active.
        var code = await F.RequestOtpCode(u);
        var verify = await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code, newPin = ApiFactory.StrongPin });
        var first = await Tokens(verify);
        Assert.NotNull(first.RefreshToken);
        Assert.NotNull(first.DeviceToken);
        Assert.Equal(UserStatus.Active, await Db(db => db.Users.Where(x => x.Id == u.UserId).Select(x => x.Status).SingleAsync()));
        var me = await Bearer(first.AccessToken).GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        // 3) PIN ile giriş (cihaz belirteci ile tanınan cihaz)
        var login = await Tokens(await Login(u.Tc, ApiFactory.StrongPin, first.DeviceToken));
        Assert.Null(login.DeviceToken); // tanınan cihaza yeni cihaz belirteci verilmez
        Assert.Equal(HttpStatusCode.OK, (await Bearer(login.AccessToken).GetAsync("/api/me")).StatusCode);
        Assert.True(login.AccessTokenExpiresAt - DateTimeOffset.UtcNow < TimeSpan.FromMinutes(16));

        // 4) Refresh rotasyonu
        var refreshed = await Tokens(await Refresh(login.RefreshToken));
        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, (await Bearer(refreshed.AccessToken).GetAsync("/api/me")).StatusCode);

        // 5) Çıkış: refresh ve cihaz tanıması iptal
        Assert.Equal(HttpStatusCode.NoContent, (await Post("/api/auth/logout", new { refreshToken = refreshed.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(refreshed.RefreshToken)).StatusCode);
        var deviceHash = Api.Modules.Auth.Services.AuthCrypto.Sha256(login.DeviceToken ?? first.DeviceToken!);
        Assert.NotNull(await Db(db => db.TrustedDevices.Where(d => d.UserId == u.UserId && d.TokenHash == deviceHash).Select(d => d.RevokedAt).FirstAsync()));
        // Çıkış yinelemesi ve bilinmeyen belirteç aynı yanıt
        Assert.Equal(HttpStatusCode.NoContent, (await Post("/api/auth/logout", new { refreshToken = "x" })).StatusCode);
    }

    [DbFact]
    public async Task Otp_request_gives_identical_response_for_every_case()
    {
        var registered = await F.CreateUser([], withHousehold: true, status: UserStatus.NotActivated);
        var inactive = await F.CreateUser([], status: UserStatus.Inactive);
        var wrongPhone = await F.CreateUser([]);
        F.Sms.Clear();

        var cases = new (string Tc, string Phone)[]
        {
            (registered.Tc, registered.Phone),                  // eşleşir
            (ApiFactory.NewTc(), ApiFactory.NewPhone()),         // kayıtsız TC
            (wrongPhone.Tc, ApiFactory.NewPhone()),              // eşleşmeyen telefon
            (inactive.Tc, inactive.Phone),                       // pasif kullanıcı
        };
        var bodies = new List<(HttpStatusCode, string)>();
        foreach (var (tc, phone) in cases)
        {
            var r = await Post("/api/auth/otp/request", new { nationalId = tc, phone });
            bodies.Add((r.StatusCode, await r.Content.ReadAsStringAsync()));
        }
        Assert.All(bodies, b => Assert.Equal(HttpStatusCode.OK, b.Item1));
        Assert.Single(bodies.Select(b => b.Item2).Distinct()); // gövde birebir aynı

        await F.RunJobs();
        Assert.Single(F.Sms.Messages); // yalnızca eşleşen kişiye SMS gitti
        Assert.Equal(Api.Common.Security.PhoneNumber.TryNormalize(registered.Phone, out var p) ? p : "", F.Sms.Messages[0].PhoneE164);
    }

    [DbFact]
    public async Task Otp_request_response_time_does_not_reveal_registration()
    {
        var registered = await F.CreateUser([], status: UserStatus.NotActivated);
        async Task<double> Time((string Tc, string Phone) who)
        {
            var sw = Stopwatch.StartNew();
            await Post("/api/auth/otp/request", new { nationalId = who.Tc, phone = who.Phone });
            return sw.Elapsed.TotalMilliseconds;
        }
        // Isınma (iki yol da), sonra bilinen/bilinmeyen İÇ İÇE örneklenir: makine yükü iki örnek kümesini de aynı ölçüde etkiler.
        await Time((registered.Tc, registered.Phone));
        await Time((ApiFactory.NewTc(), ApiFactory.NewPhone()));
        var knownTimes = new List<double>(); var unknownTimes = new List<double>();
        for (var i = 0; i < 15; i++)
        {
            knownTimes.Add(await Time((registered.Tc, registered.Phone)));
            unknownTimes.Add(await Time((ApiFactory.NewTc(), ApiFactory.NewPhone())));
        }
        var known = knownTimes.Order().ElementAt(7); var unknown = unknownTimes.Order().ElementAt(7);
        // Amaç: kayıtlı/kayıtsız ayrımı yanıt süresinden anlaşılmasın (SMS/iş istek yolunda olsaydı sistematik ve büyük fark olurdu).
        // Yük altında tek tek örnekler sapar; medyan karşılaştırılır ve tolerans makul tutulur.
        Assert.True(Math.Abs(known - unknown) < Math.Max(200, 2 * Math.Min(known, unknown)), $"bilinen={known:F0}ms bilinmeyen={unknown:F0}ms");
        Assert.Empty(F.Sms.Messages); // istek yolunda SMS yok; iş çalıştırılmadı
    }

    [DbFact]
    public async Task Sms_is_not_sent_in_the_request_path()
    {
        var u = await F.CreateUser([]);
        F.Sms.Clear();
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/auth/otp/request", new { nationalId = u.Tc, phone = u.Phone })).StatusCode);
        Assert.Empty(F.Sms.Messages);      // kuyruğa alındı, henüz gönderilmedi
        await F.RunJobs();
        Assert.Single(F.Sms.Messages);
        Assert.True(await Db(db => db.OtpRequestJobs.AnyAsync(j => j.ProcessedAt != null)));
    }

    [DbFact]
    public async Task Login_failures_look_the_same_for_unknown_notactivated_wrongpin_and_invalid_pin_accounts()
    {
        var (withPin, _) = await UserWithPin();
        var notActivated = await F.CreateUser([], status: UserStatus.NotActivated);
        var inactiveUser = await F.CreateUser([], status: UserStatus.Inactive);
        var noPin = await F.CreateUser([]); // Active ama PIN yok (geçersizleşmiş)

        var results = new List<(HttpStatusCode, string?, string?)>();
        foreach (var tc in new[] { ApiFactory.NewTc(), notActivated.Tc, inactiveUser.Tc, noPin.Tc, withPin.Tc })
        {
            var r = await Login(tc, "000001");
            var j = await Json(r);
            results.Add((r.StatusCode, j.GetProperty("detail").GetString(), j.GetProperty("code").GetString()));
        }
        Assert.All(results, x => Assert.Equal(HttpStatusCode.Unauthorized, x.Item1));
        Assert.Single(results.Select(x => x.Item2).Distinct());
        Assert.Single(results.Select(x => x.Item3).Distinct());
        Assert.Contains("PIN'imi unuttum", results[0].Item2);
    }

    [DbFact]
    public async Task Otp_new_code_revokes_old_other_ip_wrong_attempts_do_not_burn_the_code_and_code_is_single_use()
    {
        var u = await F.CreateUser([]);
        var first = await F.RequestOtpCode(u);
        var second = await F.RequestOtpCode(u);
        var wrongCode = first == second ? "000000" : first;
        if (wrongCode == second) wrongCode = "000001";
        // Eski kod iptal
        var old = await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code = first == second ? "000000" : first, newPin = ApiFactory.StrongPin });
        Assert.Equal(HttpStatusCode.BadRequest, old.StatusCode);
        Assert.Equal("invalid_otp", ProblemCode(await Json(old)));

        // Başka IP'lerden gelen yanlış denemeler (her IP kendi sınırında) kurbanın geçerli kodunu YAKMAZ
        for (var i = 0; i < 12; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code = wrongCode, newPin = ApiFactory.StrongPin }, NewIp())).StatusCode);
        Assert.True(await Db(db => db.OtpCodes.AnyAsync(o => o.UserId == u.UserId && o.ConsumedAt == null && o.InvalidatedAt == null)));
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code = second, newPin = ApiFactory.StrongPin })).StatusCode);

        // Tek kullanımlık
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code = second, newPin = ApiFactory.StrongPin })).StatusCode);
    }

    [DbFact]
    public async Task Weak_pin_is_rejected_with_rule_message_and_code_stays_usable()
    {
        var u = await F.CreateUser([]);
        var code = await F.RequestOtpCode(u);
        var weak = await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code, newPin = "123456" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        var body = await Json(weak);
        Assert.Contains("ardışık", body.GetProperty("errors").GetProperty("newPin")[0].GetString());
        var birth = await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code, newPin = "198512" });
        Assert.Contains("doğum yılı", (await Json(birth)).GetProperty("errors").GetProperty("newPin")[0].GetString());
        var tcPart = await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code, newPin = u.Tc.Substring(3, 6) });
        Assert.Equal(HttpStatusCode.BadRequest, tcPart.StatusCode);
        // Zayıf PIN denemeleri OTP hakkını harcamaz
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code, newPin = ApiFactory.StrongPin })).StatusCode);
    }

    [DbFact]
    public async Task Inactive_user_cannot_be_opened_through_otp()
    {
        var u = await F.CreateUser([], status: UserStatus.Inactive);
        F.Sms.Clear();
        await Post("/api/auth/otp/request", new { nationalId = u.Tc, phone = u.Phone });
        await F.RunJobs();
        Assert.Empty(F.Sms.Messages);
        var r = await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code = "123456", newPin = ApiFactory.StrongPin });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(UserStatus.Inactive, await Db(db => db.Users.Where(x => x.Id == u.UserId).Select(x => x.Status).SingleAsync()));
    }

    [DbFact]
    public async Task Otp_reset_closes_old_sessions_and_old_pin()
    {
        var (u, first) = await UserWithPin();
        var code = await F.RequestOtpCode(u);
        var newPin = "486213";
        var fresh = await Tokens(await Post("/api/auth/otp/verify", new { nationalId = u.Tc, code, newPin }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(first.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(first.AccessToken).GetAsync("/api/me")).StatusCode); // eski erişim belirteci de geçersiz
        Assert.Equal(HttpStatusCode.OK, (await Bearer(fresh.AccessToken).GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Tc, ApiFactory.StrongPin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, newPin)).StatusCode);
    }

    [DbFact]
    public async Task Change_pin_checks_old_pin_policy_and_closes_other_sessions()
    {
        var (u, session) = await UserWithPin();
        var other = await Tokens(await Login(u.Tc, ApiFactory.StrongPin));
        var client = Bearer(session.AccessToken);

        var wrong = await client.PostAsJsonAsync("/api/auth/change-pin", new { currentPin = "111112", newPin = "486213", deviceToken = session.DeviceToken });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("Mevcut PIN", (await Json(wrong)).GetProperty("errors").GetProperty("currentPin")[0].GetString());
        var weak = await client.PostAsJsonAsync("/api/auth/change-pin", new { currentPin = ApiFactory.StrongPin, newPin = "121212", deviceToken = session.DeviceToken });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        var same = await client.PostAsJsonAsync("/api/auth/change-pin", new { currentPin = ApiFactory.StrongPin, newPin = ApiFactory.StrongPin, deviceToken = session.DeviceToken });
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await F.CreateClient().PostAsJsonAsync("/api/auth/change-pin", new { currentPin = "1", newPin = "2" })).StatusCode);

        var ok = await Tokens(await client.PostAsJsonAsync("/api/auth/change-pin", new { currentPin = ApiFactory.StrongPin, newPin = "486213", deviceToken = session.DeviceToken }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(other.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(other.AccessToken).GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Bearer(ok.AccessToken).GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Tc, ApiFactory.StrongPin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, "486213")).StatusCode);
    }

    [DbFact]
    public async Task Cookie_mode_keeps_refresh_in_httponly_strict_cookie_and_rejects_cross_origin()
    {
        var (u, _) = await UserWithPin();
        var cookieHeader = ("X-Auth-Mode", "cookie");
        var resp = await Login(u.Tc, ApiFactory.StrongPin, null, NewIp(), cookieHeader);
        var body = await Tokens(resp);
        Assert.Null(body.RefreshToken);
        Assert.Null(body.DeviceToken);
        var cookies = resp.Headers.GetValues("Set-Cookie").ToList();
        var refresh = Assert.Single(cookies, c => c.StartsWith("mk_refresh="));
        Assert.Contains("httponly", refresh, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", refresh, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", refresh, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", refresh, StringComparison.OrdinalIgnoreCase);
        var device = Assert.Single(cookies, c => c.StartsWith("mk_device="));
        Assert.Contains("httponly", device, StringComparison.OrdinalIgnoreCase);

        string Pair(string c) => c.Split(';')[0];
        var cookie = $"{Pair(refresh)}; {Pair(device)}";

        // Çerezle yenileme (gövdesiz) çalışır
        var ok = await F.CreateClient().SendAsync(Req(HttpMethod.Post, "/api/auth/refresh", null, NewIp(), cookieHeader, ("Cookie", cookie), ("Origin", "http://localhost")));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Null((await ok.Content.ReadFromJsonAsync<ApiFactory.TokenBody>())!.RefreshToken);

        // Çapraz kaynak / çapraz site reddedilir (CSRF)
        var cross = await F.CreateClient().SendAsync(Req(HttpMethod.Post, "/api/auth/refresh", null, NewIp(), cookieHeader, ("Cookie", Pair(ok.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("mk_refresh=")))), ("Origin", "https://evil.example")));
        Assert.Equal(HttpStatusCode.Forbidden, cross.StatusCode);
        var site = await F.CreateClient().SendAsync(Req(HttpMethod.Post, "/api/auth/logout", null, NewIp(), cookieHeader, ("Cookie", cookie), ("Sec-Fetch-Site", "cross-site")));
        Assert.Equal(HttpStatusCode.Forbidden, site.StatusCode);

        // Çerez modu başlığı olmadan çerez gövde yerine geçmez
        var noMode = await F.CreateClient().SendAsync(Req(HttpMethod.Post, "/api/auth/refresh", null, NewIp(), ("Cookie", cookie)));
        Assert.Equal(HttpStatusCode.Unauthorized, noMode.StatusCode);

        // Çıkış çerezleri siler
        var out1 = await F.CreateClient().SendAsync(Req(HttpMethod.Post, "/api/auth/logout", null, NewIp(), cookieHeader, ("Cookie", cookie)));
        Assert.Equal(HttpStatusCode.NoContent, out1.StatusCode);
        Assert.Contains(out1.Headers.GetValues("Set-Cookie"), c => c.StartsWith("mk_refresh=;") || c.Contains("expires=Thu, 01 Jan 1970"));
    }

    [DbFact]
    public async Task Notifications_list_mark_read_and_are_private()
    {
        var (u, session) = await UserWithPin();
        var (v, _) = await UserWithPin();
        // Uyarı üret: tanınmayan cihazdan hatalı deneme
        await Login(u.Tc, "000001");
        var client = Bearer(session.AccessToken);
        var list = await Json(await client.GetAsync("/api/notifications"));
        Assert.Equal(1, list.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, list.GetProperty("unreadCount").GetInt32());
        var n = list.GetProperty("items")[0];
        Assert.Equal("security.unrecognized_device_attempt", n.GetProperty("type").GetString());
        Assert.False(n.GetProperty("isRead").GetBoolean());
        var text = n.GetProperty("title").GetString() + n.GetProperty("body").GetString();
        Assert.DoesNotContain(u.Tc, text);
        Assert.DoesNotContain(u.Phone, text);

        var id = n.GetProperty("id").GetGuid();
        // Başkası okuyamaz / işaretleyemez
        var other = Bearer((await Tokens(await Login(v.Tc, ApiFactory.StrongPin))).AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/notifications/{id}/read", null)).StatusCode);
        Assert.Equal(0, (await Json(await other.GetAsync("/api/notifications"))).GetProperty("totalCount").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/notifications/{id}/read", null)).StatusCode);
        var after = await Json(await client.GetAsync("/api/notifications?unreadOnly=true"));
        Assert.Equal(0, after.GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized, (await F.CreateClient().GetAsync("/api/notifications")).StatusCode);
    }

    [DbFact]
    public async Task Audit_records_login_events_for_system_owner_and_never_contains_secrets()
    {
        var testStart = DateTimeOffset.UtcNow.AddMinutes(-1);
        var (u, session) = await UserWithPin();
        var code = await F.RequestOtpCode(u);
        // Başarısız LoginCommand sayısı bu testin eylemiyle artmalı (ortak veritabanında başka testlerin kayıtları ve ileri alınmış saatleri
        // listeyi doldurabildiğinden ilk sayfaya bakmak deterministik değildir).
        var failedLoginsBefore = await Db(db => db.AuditLogs.CountAsync(a => a.Operation == "LoginCommand" && !a.Success));
        await Login(u.Tc, "000001");
        await Login(u.Tc, ApiFactory.StrongPin);
        await Post("/api/auth/logout", new { refreshToken = session.RefreshToken });
        await Post("/api/auth/refresh", new { refreshToken = session.RefreshToken });

        var ss = await F.CreateUser(["system-owner"]);
        // (diğer testler saati ileri aldığından zaman sırası güvenilmez; işlem adıyla süzülür)
        async Task<System.Text.Json.JsonElement> Logs(string op) => await Json(await F.ClientFor(ss.UserId).GetAsync($"/api/audit-logs?operation={op}&pageSize=100"));
        foreach (var op in new[] { "LoginCommand", "RequestOtpCommand", "SetPinWithOtpCommand", "LogoutCommand", "RefreshTokenCommand" })
            Assert.True((await Logs(op)).GetProperty("totalCount").GetInt32() > 0, op); // sistem sahibi (teknik kayıtlar) görebilir
        Assert.True(await Db(db => db.AuditLogs.CountAsync(a => a.Operation == "LoginCommand" && !a.Success)) > failedLoginsBefore);
        Assert.All((await Logs("LoginCommand")).GetProperty("items").EnumerateArray(), i => Assert.True(i.TryGetProperty("success", out _)));

        var all = await Db(async db => string.Join(Environment.NewLine,
            (await db.AuditLogs.Where(a => a.OccurredAt >= testStart).Select(a => new { a.Changes, a.Details, a.Note }).ToListAsync()).Select(a => a.Changes + "|" + a.Details + "|" + a.Note)));
        // Kısa sayısal sırlar (6 haneli PIN/OTP) ortak veritabanında rastgele GUID/sayı içinde tesadüfen geçebilir; bu yüzden TAM belirteç
        // olarak (önünde/arkasında harf-rakam-tire yok) aranır. Uzun sırlar düz alt dize olarak aranır.
        foreach (var secret in new[] { u.Tc, ApiFactory.StrongPin, code, session.RefreshToken!, session.DeviceToken!, session.AccessToken })
            Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex($"(?<![0-9A-Za-z-]){System.Text.RegularExpressions.Regex.Escape(secret)}(?![0-9A-Za-z-])"), all);
        var hashes = await Db(db => db.Users.Where(x => x.Id == u.UserId).Select(x => x.PinHash!).SingleAsync());
        Assert.DoesNotContain(hashes, all);
    }

    [DbFact]
    public async Task Sms_channel_household_gets_alert_by_sms_not_in_app()
    {
        var (u, _) = await UserWithPin(household: true);
        await Db(async db =>
        {
            var h = await db.Households.SingleAsync(x => x.Id == u.HouseholdId);
            h.NotificationChannel = NotificationChannel.Sms;
            await db.SaveChangesAsync();
            return 0;
        });
        F.Sms.Clear();
        await Login(u.Tc, "000001");
        await Login(u.Tc, "000001"); // seyreltme: ikinci uyarı yok
        Assert.Equal(0, await Db(db => db.Notifications.CountAsync(n => n.UserId == u.UserId)));
        Assert.Equal(1, await Db(db => db.SmsOutbox.CountAsync(x => x.PersonId == u.PersonId)));
        await F.RunJobs();
        var sms = Assert.Single(F.Sms.Messages);
        Assert.Equal(SmsKind.Alert, sms.Kind);
        Assert.DoesNotContain(u.Tc, sms.Text);
        Assert.DoesNotContain(u.Phone, sms.Text);
    }
}
