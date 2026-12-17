using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Prices.Domain;
using MultiKoop.Api.Modules.Reservations.Domain;
using MultiKoop.Api.Modules.Reservations.Services;

namespace MultiKoop.IntegrationTests;

/// <summary>
/// Faz 8 tabanı. Testler gerçek saat + ileri alınabilen sahte saat üzerinde çalışır; gün/saat dönümünde kırılmasın diye her test saati
/// "yarın 06:00 (Türkiye)"ye alır ve tüm saatleri <see cref="At"/> ile bu güne göre üretir (D0 = test günü).
/// </summary>
public abstract class Faz8TestBase : LedgerTestBase
{
    protected ApiFactory.TestUser Waterman = null!, Operator = null!, Operator2 = null!;
    protected DateOnly D0;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        if (F is null) return;
        await F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(@"
DELETE FROM reservation_corrections;
DELETE FROM reservations;
DELETE FROM pool_status_changes;
DELETE FROM reservation_resources;
DELETE FROM water_pools;
UPDATE reservation_settings SET water_max_hours = 4, water_min_gap_hours = 240, horizon_days = 30, farmer_cancel_hours_before = 12, machine_max_open_requests = 2;
DELETE FROM sms_outbox;"));
        var target = TurkeyTime.StartOfDay(TurkeyTime.ToLocalDate(F.Clock.GetUtcNow()).AddDays(1)).AddHours(6);
        F.Clock.Advance(target - F.Clock.GetUtcNow());
        D0 = Today;
        Waterman = await F.CreateUser(["waterman"]);
        Operator = await F.CreateUser(["machine-operator"]);
        Operator2 = await F.CreateUser(["machine-operator"]);
        await SetPrice("water", 100m);
    }

    protected DateOnly Today => TurkeyTime.ToLocalDate(F.Clock.GetUtcNow());

    /// <summary>Test gününe (D0) göre <paramref name="dayOffset"/> gün sonrası, Türkiye saatiyle "HH:mm".</summary>
    protected DateTimeOffset At(int dayOffset, string hhmm) => TurkeyTime.StartOfDay(D0.AddDays(dayOffset)).Add(TimeSpan.Parse(hhmm));

    protected void AdvanceTo(DateTimeOffset instant)
    {
        var now = F.Clock.GetUtcNow();
        if (instant > now) F.Clock.Advance(instant - now);
    }

    protected static string Q(DateTimeOffset t) => Uri.EscapeDataString(t.ToString("o"));

    // ---- fiyat ----
    protected Task SetPrice(string code, decimal? price) => F.WithDb(async (db, _) =>
    {
        var item = await db.PriceItems.Where(i => i.Code == code).Select(i => i.Id).SingleAsync();
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE price_versions DISABLE TRIGGER USER; DELETE FROM price_versions WHERE price_item_id = {0}; ALTER TABLE price_versions ENABLE TRIGGER USER;", item);
        if (price is { } p)
        {
            db.PriceVersions.Add(new PriceVersion { Id = Guid.CreateVersion7(), PriceItemId = item, Price = p, ValidFrom = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero), CreatedAt = F.Clock.GetUtcNow() });
            await db.SaveChangesAsync();
        }
    });

    protected Task AddPriceFrom(string code, DateOnly from, decimal price) => F.WithDb(async (db, _) =>
    {
        var item = await db.PriceItems.Where(i => i.Code == code).Select(i => i.Id).SingleAsync();
        db.PriceVersions.Add(new PriceVersion { Id = Guid.CreateVersion7(), PriceItemId = item, Price = price, ValidFrom = TurkeyTime.StartOfDay(from), CreatedAt = F.Clock.GetUtcNow() });
        await db.SaveChangesAsync();
    });

    protected Task<string> PriceCodeOf(Guid resourceId) => F.WithDb((db, _) =>
        db.ReservationResources.Where(r => r.Id == resourceId).Join(db.PriceItems, r => r.PriceItemId, i => i.Id, (_, i) => i.Code).SingleAsync());

    // ---- tanımlar ----
    protected async Task<Guid> NewPool(string? name = null) =>
        (await Ok(await As(Board).PostAsJsonAsync("/api/reservations/pools", new { name = name ?? $"Havuz {Guid.NewGuid():N}"[..20] }))).GetProperty("id").GetGuid();

    protected async Task<Guid> NewWell(Guid? pool = null, string? name = null) =>
        (await Ok(await As(Board).PostAsJsonAsync("/api/reservations/resources", new { kind = "Well", name = name ?? $"Kuyu {Guid.NewGuid():N}"[..20], poolId = pool ?? await NewPool() }))).GetProperty("id").GetGuid();

    /// <summary>Makine + saat ücreti (ücretsiz makine onaylanamaz); ücretsiz denemek için <c>SetPrice(code, null)</c>.</summary>
    protected async Task<Guid> NewMachine(decimal? maxHours = null, int? minGapHours = null, string? name = null)
    {
        var id = (await Ok(await As(Board).PostAsJsonAsync("/api/reservations/resources", new { kind = "Machine", name = name ?? $"Makine {Guid.NewGuid():N}"[..20], maxHours, minGapHours }))).GetProperty("id").GetGuid();
        await SetPrice(await PriceCodeOf(id), 50m);
        return id;
    }

    // ---- talepler ----
    protected Task<HttpResponseMessage> Req(ApiFactory.TestUser who, Guid resource, DateTimeOffset start, DateTimeOffset end, Guid? household = null, string? overrideReason = null, Guid? clientId = null) =>
        As(who).PostAsJsonAsync("/api/reservations/requests", new { clientId, resourceId = resource, startAt = start, endAt = end, householdId = household, overrideReason, note = (string?)null });

    protected async Task<Guid> Pending(ApiFactory.TestUser who, Guid resource, DateTimeOffset start, DateTimeOffset end, Guid? household = null, string? overrideReason = null) =>
        (await Ok(await Req(who, resource, start, end, household, overrideReason))).GetProperty("reservation").GetProperty("id").GetGuid();

    protected Task<HttpResponseMessage> Act(ApiFactory.TestUser who, Guid id, string action, object? body = null) =>
        As(who).PostAsJsonAsync($"/api/reservations/requests/{id}/{action}", body ?? new { });

    /// <summary>Kuyu rezervasyonu: çiftçi talep eder, sucu onaylar.</summary>
    protected async Task<Guid> ApprovedWell(ApiFactory.TestUser farmer, Guid well, DateTimeOffset start, DateTimeOffset end)
    {
        var id = await Pending(farmer, well, start, end);
        await Ok(await Act(Waterman, id, "approve"));
        return id;
    }

    /// <summary>Makine rezervasyonu: çiftçi talep eder, makine operatörü onaylar ve operatör atar.</summary>
    protected async Task<Guid> ApprovedMachine(ApiFactory.TestUser farmer, Guid machine, DateTimeOffset start, DateTimeOffset end, ApiFactory.TestUser? op = null)
    {
        var id = await Pending(farmer, machine, start, end);
        await Ok(await Act(Operator, id, "approve", new { operatorUserId = (op ?? Operator2).UserId }));
        return id;
    }

    protected Task<Reservation> Res(Guid id) => F.WithDb((db, _) => db.Reservations.AsNoTracking().SingleAsync(r => r.Id == id));

    protected Task<List<MultiKoop.Api.Modules.Ledger.Domain.LedgerEntry>> LedgerOf(Guid reservationId) =>
        F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().Where(e => e.SourceRecordId == reservationId || (e.ReversesEntryId != null && db.LedgerEntries.Any(o => o.Id == e.ReversesEntryId && o.SourceRecordId == reservationId)))
            .OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync());

    protected async Task<int> RunExpiry()
    {
        using var scope = F.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IReservationExpiryProcessor>().ProcessDue(default);
    }

    protected Task SetChannel(ApiFactory.TestUser u, NotificationChannel channel) =>
        F.WithDb((db, _) => db.Households.Where(h => h.Id == u.HouseholdId).ExecuteUpdateAsync(s => s.SetProperty(h => h.NotificationChannel, channel)));

    protected Task<List<MultiKoop.Api.Modules.Notifications.Notification>> NotesOf(Guid userId, string type) =>
        F.WithDb((db, _) => db.Notifications.AsNoTracking().Where(n => n.UserId == userId && n.Type == type).ToListAsync());

    protected static decimal Dec(JsonElement e, string name) => e.GetProperty(name).GetDecimal();
}
