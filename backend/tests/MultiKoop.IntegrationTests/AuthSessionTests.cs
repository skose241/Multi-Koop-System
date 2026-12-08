using System.Net;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Auth.Services;

namespace MultiKoop.IntegrationTests;

/// <summary>Refresh rotasyonu, çalınma tespiti, ömürler, hesap durumu değişimlerinde oturum iptali.</summary>
public sealed class AuthSessionTests : AuthTestBase
{
    [DbFact]
    public async Task Reusing_a_rotated_refresh_token_detects_theft_and_revokes_the_whole_chain()
    {
        var (u, first) = await UserWithPin();
        var second = await Tokens(await Refresh(first.RefreshToken));
        var third = await Tokens(await Refresh(second.RefreshToken));

        // Saldırgan eski (rotasyonla kullanılmış) belirteci TOLERANS SÜRESİ DIŞINDA tekrar kullanır (tolerans içi: bkz. AuthRefreshToleranceTests)
        F.Clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(first.RefreshToken)).StatusCode);
        // zincirin tamamı iptal: en yeni belirteç de çalışmaz
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(third.RefreshToken)).StatusCode);
        // çalınmış olabilecek erişim belirteci de hemen geçersiz
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(third.AccessToken).GetAsync("/api/me")).StatusCode);
        // cihaz tanıması iptal
        var devHash = AuthCrypto.Sha256(first.DeviceToken!);
        Assert.NotNull(await Db(db => db.TrustedDevices.Where(d => d.TokenHash == devHash).Select(d => d.RevokedAt).SingleAsync()));
        Assert.True(await Db(db => db.AuditLogs.AnyAsync(a => a.Operation == "TokenTheftDetected")));
        Assert.True(await Db(db => db.Notifications.AnyAsync(n => n.UserId == u.UserId && n.Type == "security.session_theft_suspected")));
        // Hesap sahibi PIN ile yeniden girebilir
        Assert.Equal(HttpStatusCode.OK, (await Login(u.Tc, ApiFactory.StrongPin)).StatusCode);
    }

    [DbFact]
    public async Task Refresh_tokens_are_stored_hashed_and_garbage_is_rejected()
    {
        var (u, session) = await UserWithPin();
        var rows = await Db(db => db.RefreshTokens.Where(t => t.UserId == u.UserId).Select(t => t.TokenHash).ToListAsync());
        Assert.DoesNotContain(session.RefreshToken!, rows);
        Assert.Contains(AuthCrypto.Sha256(session.RefreshToken!), rows);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh("not-a-token")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post("/api/auth/refresh", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Refresh(new string('a', 500))).StatusCode);
    }

    [DbFact]
    public async Task Sliding_lifetime_expires_after_thirty_days_without_use()
    {
        var (_, session) = await UserWithPin();
        F.Clock.Advance(TimeSpan.FromDays(31));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(session.RefreshToken)).StatusCode);
    }

    [DbFact]
    public async Task Absolute_lifetime_ends_the_chain_at_ninety_days_even_with_regular_use()
    {
        var (_, session) = await UserWithPin();
        var token = session.RefreshToken;
        foreach (var day in new[] { 29, 29, 29 }) // gün 29, 58, 87
        {
            F.Clock.Advance(TimeSpan.FromDays(day));
            var r = await Tokens(await Refresh(token));
            token = r.RefreshToken;
        }
        // Son belirtecin ömrü mutlak sınırla (gün 90) kısıtlıdır
        var expires = await Db(db => db.RefreshTokens.Where(t => t.TokenHash == AuthCrypto.Sha256(token!)).Select(t => new { t.ExpiresAt, t.FamilyExpiresAt }).SingleAsync());
        Assert.Equal(expires.FamilyExpiresAt, expires.ExpiresAt);
        F.Clock.Advance(TimeSpan.FromDays(4)); // gün 91
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(token)).StatusCode);
    }

    [DbFact]
    public async Task Responsible_change_kills_old_pin_sessions_and_devices_and_new_responsible_starts_with_otp()
    {
        var (oldUser, session) = await UserWithPin(household: true, roles: ["cashier"]);
        var accountant = await F.CreateUser(["accounting"]);
        var newTc = ApiFactory.NewTc(); var newPhone = ApiFactory.NewPhone();
        var r = await F.ClientFor(accountant.UserId).PostAsync($"/api/households/{oldUser.HouseholdId}/responsible",
            JsonContent(new { newResponsible = new { fullName = "Yeni Sorumlu", nationalId = newTc, phone = newPhone } }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        // Eski kullanıcı (kasiyer rolü olduğu için Active kalır): PIN geçersiz, oturumlar/cihazlar iptal
        Assert.Null(await Db(db => db.Users.Where(x => x.Id == oldUser.UserId).Select(x => x.PinHash).SingleAsync()));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(session.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(session.AccessToken).GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(oldUser.Tc, ApiFactory.StrongPin, session.DeviceToken)).StatusCode);

        // Yeni sorumlu: PIN yok, ilk giriş OTP ile
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(newTc, "739402")).StatusCode);
        F.Sms.Clear();
        await Post("/api/auth/otp/request", new { nationalId = newTc, phone = newPhone });
        await F.RunJobs();
        var code = F.Sms.LastCodeFor(Api.Common.Security.PhoneNumber.TryNormalize(newPhone, out var p) ? p : "");
        Assert.NotNull(code);
        var tokens = await Tokens(await Post("/api/auth/otp/verify", new { nationalId = newTc, code, newPin = ApiFactory.StrongPin }));
        var me = await Json(await Bearer(tokens.AccessToken).GetAsync("/api/me"));
        Assert.Equal(oldUser.HouseholdId, me.GetProperty("householdId").GetGuid());
    }

    [DbFact]
    public async Task Deactivation_and_reactivation_revoke_pin_sessions_and_devices()
    {
        var (u, session) = await UserWithPin();
        var ss = F.ClientFor((await F.CreateUser(["system-owner"])).UserId);

        Assert.Equal(HttpStatusCode.OK, (await ss.PostAsync($"/api/users/{u.UserId}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(session.AccessToken).GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(session.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Tc, ApiFactory.StrongPin, session.DeviceToken)).StatusCode);
        Assert.Null(await Db(db => db.Users.Where(x => x.Id == u.UserId).Select(x => x.PinHash).SingleAsync()));
        // Pasif kullanıcı OTP ile açılamaz
        F.Sms.Clear();
        await Post("/api/auth/otp/request", new { nationalId = u.Tc, phone = u.Phone });
        await F.RunJobs();
        Assert.Empty(F.Sms.Messages);

        Assert.Equal(HttpStatusCode.OK, (await ss.PostAsync($"/api/users/{u.UserId}/reactivate", null)).StatusCode);
        Assert.Equal(UserStatus.NotActivated, await Db(db => db.Users.Where(x => x.Id == u.UserId).Select(x => x.Status).SingleAsync()));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(u.Tc, ApiFactory.StrongPin, session.DeviceToken)).StatusCode); // eski PIN çalışmaz
        var again = await F.ActivateWithPin(u, "486213"); // OTP ile yeniden aktivasyon
        Assert.Equal(HttpStatusCode.OK, (await Bearer(again.AccessToken).GetAsync("/api/me")).StatusCode);
    }

    private static System.Net.Http.HttpContent JsonContent(object o) => System.Net.Http.Json.JsonContent.Create(o);
}
