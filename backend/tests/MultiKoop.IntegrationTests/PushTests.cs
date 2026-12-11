using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Notifications;
using static MultiKoop.IntegrationTests.ApiFactory;

namespace MultiKoop.IntegrationTests;

public sealed class PushTests : AuthTestBase
{
    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        if (F is null) return;
        await F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("DELETE FROM push_outbox; DELETE FROM push_tickets; DELETE FROM push_devices;"));
    }

    private static string NewToken() => $"ExponentPushToken[{Guid.NewGuid():N}]";

    private async Task<bool> Register(TokenBody session, string pushToken, string? deviceToken = null)
    {
        var r = await Bearer(session.AccessToken).PostAsJsonAsync("/api/notifications/push-device", new { pushToken, deviceToken = deviceToken ?? session.DeviceToken });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await Json(r)).GetProperty("registered").GetBoolean();
    }

    private async Task<(TestUser User, TokenBody Session, string Token)> Phone()
    {
        var u = await F.CreateUser([]);
        var session = await F.ActivateWithPin(u);
        var token = NewToken();
        Assert.True(await Register(session, token));
        return (u, session, token);
    }

    private Task<Guid> Notify(Guid userId, string type = NotificationTypes.MilkRecorded, string body = "Bugün sabah 23,5 kg süt kaydedildi.") =>
        F.WithDb(async (db, _) =>
        {
            var n = new Notification { Id = Guid.CreateVersion7(), UserId = userId, Type = type, Title = "Süt kaydı", Body = body, CreatedAt = F.Clock.GetUtcNow() };
            db.Notifications.Add(n);
            await db.SaveChangesAsync();
            return n.Id;
        });

    private async Task RunPush(bool receipts = false)
    {
        using var scope = F.Services.CreateScope();
        var p = scope.ServiceProvider.GetRequiredService<IPushProcessor>();
        if (receipts) await p.CheckReceipts(default);
        else await p.ProcessPending(default);
    }

    private Task<int> Pending() => F.WithDb((db, _) => db.PushOutbox.CountAsync());
    private Task<bool> HasDevice(string token) => F.WithDb((db, _) => db.PushDevices.AnyAsync(d => d.Token == token));

    [DbFact]
    public async Task Notification_is_pushed_once_with_generic_text()
    {
        var (u, _, token) = await Phone();
        var id = await Notify(u.UserId);
        await RunPush();
        await RunPush();
        var m = Assert.Single(F.Push.Messages);
        Assert.Equal((token, id, "Yeni süt kaydınız var."), (m.Token, m.NotificationId, m.Body));
        Assert.DoesNotContain(m.Title + m.Body, char.IsDigit);
        Assert.Equal(0, await Pending());
    }

    [DbFact]
    public async Task Rolled_back_notification_leaves_no_push()
    {
        var (u, _, _) = await Phone();
        await F.WithDb(async (db, _) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), UserId = u.UserId, Type = "x", Title = "t", Body = "b", CreatedAt = F.Clock.GetUtcNow() });
            await db.SaveChangesAsync();
            await tx.RollbackAsync();
        });
        Assert.Equal(0, await Pending());
    }

    [DbFact]
    public async Task Logout_stops_push_to_that_phone()
    {
        var (u, session, _) = await Phone();
        await Post("/api/auth/logout", new { refreshToken = session.RefreshToken });
        await Notify(u.UserId);
        await RunPush();
        Assert.Empty(F.Push.Messages);
        Assert.Equal(0, await Pending());
    }

    [DbFact]
    public async Task Push_token_of_a_closed_session_is_deleted_and_others_stay()
    {
        var (_, session, token) = await Phone();
        var (_, _, other) = await Phone();
        await Post("/api/auth/logout", new { refreshToken = session.RefreshToken });
        using var scope = F.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IPushProcessor>().RemoveRevokedDevices(default);
        Assert.False(await HasDevice(token));
        Assert.True(await HasDevice(other));
    }

    [DbFact]
    public async Task Phone_not_seen_for_ninety_days_gets_no_push()
    {
        var (u, _, _) = await Phone();
        F.Clock.Advance(TimeSpan.FromDays(91));
        await Notify(u.UserId);
        await RunPush();
        Assert.Empty(F.Push.Messages);
        Assert.Equal(0, await Pending());
    }

    [DbFact]
    public async Task Inactive_user_read_and_stale_notifications_are_not_pushed()
    {
        var (u, session, _) = await Phone();
        var read = await Notify(u.UserId);
        await Bearer(session.AccessToken).PostAsync($"/api/notifications/{read}/read", null);
        await RunPush();
        await Notify(u.UserId);
        F.Clock.Advance(TimeSpan.FromHours(25)); // sunucu uzun süre kapalıydı
        await RunPush();
        await Notify(u.UserId);
        await F.WithDb(async (db, _) => { (await db.Users.SingleAsync(x => x.Id == u.UserId)).Status = UserStatus.Inactive; await db.SaveChangesAsync(); });
        await RunPush();
        Assert.Empty(F.Push.Messages);
        Assert.Equal(0, await Pending());
    }

    [DbFact]
    public async Task Same_phone_moves_to_the_new_user()
    {
        var (first, _, token) = await Phone();
        var second = await F.CreateUser([]);
        Assert.True(await Register(await F.ActivateWithPin(second), token));
        await Notify(first.UserId);
        var id = await Notify(second.UserId);
        await RunPush();
        Assert.Equal(id, Assert.Single(F.Push.Messages).NotificationId);
    }

    [DbFact]
    public async Task Renewed_token_replaces_the_old_one_and_registering_twice_is_harmless()
    {
        var (u, session, old) = await Phone();
        Assert.True(await Register(session, old));
        var fresh = NewToken();
        Assert.True(await Register(session, fresh));
        await Notify(u.UserId);
        await RunPush();
        Assert.Equal(fresh, Assert.Single(F.Push.Messages).Token);
    }

    [DbFact]
    public async Task Registration_rejects_foreign_device_bad_token_and_anonymous()
    {
        var (_, session, _) = await Phone();
        var (_, other, _) = await Phone();
        var token = NewToken();
        Assert.False(await Register(session, token, other.DeviceToken));
        Assert.False(await HasDevice(token));
        var bad = await Bearer(session.AccessToken).PostAsJsonAsync("/api/notifications/push-device", new { pushToken = "https://kotu.example", deviceToken = session.DeviceToken });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post("/api/notifications/push-device", new { pushToken = token, deviceToken = "x" })).StatusCode);
    }

    [DbFact]
    public async Task Push_token_is_not_written_to_the_audit_log()
    {
        var (_, _, token) = await Phone();
        var logs = await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(a => a.Operation == nameof(RegisterPushDeviceCommand)).OrderByDescending(a => a.OccurredAt).Take(5).ToListAsync());
        Assert.NotEmpty(logs);
        Assert.DoesNotContain(logs, a => (a.Changes + a.Details + a.Note).Contains(token));
    }

    [DbFact]
    public async Task Provider_outage_is_retried_then_given_up()
    {
        var (u, _, _) = await Phone();
        await Notify(u.UserId);
        F.Push.Fail = _ => true;
        await RunPush();
        await RunPush(); // bekleme süresi dolmadan yeniden denenmez
        Assert.Equal(1, await F.WithDb((db, _) => db.PushOutbox.Select(x => x.Attempts).SingleAsync()));
        F.Push.Fail = _ => false;
        F.Clock.Advance(TimeSpan.FromMinutes(1));
        await RunPush();
        Assert.Single(F.Push.Messages);

        F.Push.Fail = _ => true;
        await Notify(u.UserId);
        for (var i = 0; i < 5; i++) { await RunPush(); F.Clock.Advance(TimeSpan.FromMinutes(10)); }
        Assert.Equal(0, await Pending());
    }

    [DbFact]
    public async Task Only_the_failed_chunk_is_retried()
    {
        // 60 bildirim x 2 telefon = 120 mesaj: iki istek; ikincisi düşer.
        var (u, _, _) = await Phone();
        var second = await Tokens(await Login(u.Tc, StrongPin));
        Assert.True(await Register(second, NewToken()));
        for (var i = 0; i < 60; i++) await Notify(u.UserId);
        F.Push.Fail = m => m.Count < 100;
        await RunPush();
        Assert.Equal([100], F.Push.BatchSizes);
        Assert.Equal(10, await Pending());
        F.Push.Fail = _ => false;
        F.Clock.Advance(TimeSpan.FromMinutes(1));
        await RunPush();
        Assert.Equal([100, 20], F.Push.BatchSizes);
        Assert.Equal(0, await Pending());
    }

    [DbFact]
    public async Task Uninstalled_app_is_forgotten_from_ticket_or_receipt()
    {
        var (a, _, tokenA) = await Phone();
        F.Push.TicketErrors[tokenA] = IPushSender.DeviceNotRegistered;
        await Notify(a.UserId);
        await RunPush();
        Assert.False(await HasDevice(tokenA));

        var (b, _, tokenB) = await Phone();
        await Notify(b.UserId);
        await RunPush();
        var ticket = await F.WithDb((db, _) => db.PushTickets.Select(t => t.Id).SingleAsync());
        F.Push.ReceiptResults[ticket] = IPushSender.DeviceNotRegistered;
        await RunPush(receipts: true);
        Assert.True(await HasDevice(tokenB)); // sonuç 15 dk sonra sorulur
        F.Clock.Advance(TimeSpan.FromMinutes(16));
        await RunPush(receipts: true);
        Assert.False(await HasDevice(tokenB));
        Assert.Equal(0, await F.WithDb((db, _) => db.PushTickets.CountAsync()));
    }

    [DbFact]
    public async Task Missing_receipt_waits_then_is_dropped_and_other_errors_keep_the_phone()
    {
        var (u, _, token) = await Phone();
        await Notify(u.UserId);
        await RunPush();
        F.Clock.Advance(TimeSpan.FromMinutes(16));
        await RunPush(receipts: true);
        Assert.Equal(1, await F.WithDb((db, _) => db.PushTickets.CountAsync()));
        F.Clock.Advance(TimeSpan.FromHours(24));
        await RunPush(receipts: true);
        Assert.Equal(0, await F.WithDb((db, _) => db.PushTickets.CountAsync()));

        await Notify(u.UserId);
        await RunPush();
        F.Push.ReceiptResults[await F.WithDb((db, _) => db.PushTickets.Select(t => t.Id).SingleAsync())] = "InvalidCredentials";
        F.Clock.Advance(TimeSpan.FromMinutes(16));
        await RunPush(receipts: true);
        Assert.True(await HasDevice(token));
    }
}
