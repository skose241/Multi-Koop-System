using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 3 (süt) entegrasyon testleri tabanı: süt tabloları her testte temizlenir; süt fiyatı 20,00 TL/kg.</summary>
public abstract class MilkTestBase : LedgerTestBase
{
    protected ApiFactory.TestUser Collector = null!, Collector2 = null!;
    public const decimal Price = 20m;

    protected override ApiFactory CreateFactory() => new(new Dictionary<string, string?> { ["Milk:MockDevice:FixedKg"] = "31.5" });

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        if (string.IsNullOrWhiteSpace(DbFactAttribute.ConnectionString)) return;
        await ResetMilk();
        await SetMilkPrice(Price);
        Collector = await F.CreateUser(["milk-collector"]);
        Collector2 = await F.CreateUser(["milk-collector"]);
    }

    protected Task ResetMilk() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(@"
ALTER TABLE milk_records DISABLE TRIGGER USER;
ALTER TABLE milk_corrections DISABLE TRIGGER USER;
DELETE FROM milk_corrections;
DELETE FROM milk_records;
DELETE FROM milk_route_collectors;
DELETE FROM milk_route_households;
DELETE FROM milk_routes;
DELETE FROM notifications WHERE type LIKE 'milk.%';
ALTER TABLE milk_records ENABLE TRIGGER USER;
ALTER TABLE milk_corrections ENABLE TRIGGER USER;"));

    /// <summary>Süt fiyat geçmişini sıfırlar (tetikleyiciyi yalnızca burada geçici kapatır) ve tek sürüm koyar; null = fiyat yok.</summary>
    protected Task SetMilkPrice(decimal? price) => F.WithDb(async (db, _) =>
    {
        var item = await db.PriceItems.Where(i => i.Code == "milk").Select(i => i.Id).SingleAsync();
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE price_versions DISABLE TRIGGER USER; DELETE FROM price_versions WHERE price_item_id = {0}; ALTER TABLE price_versions ENABLE TRIGGER USER;", item);
        if (price is { } p)
        {
            db.PriceVersions.Add(new MultiKoop.Api.Modules.Prices.Domain.PriceVersion
            { Id = Guid.CreateVersion7(), PriceItemId = item, Price = p, ValidFrom = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero), CreatedAt = F.Clock.GetUtcNow() });
            await db.SaveChangesAsync();
        }
    });

    /// <summary>Bu tarihten itibaren yeni süt fiyatı (test kurulumu: doğrudan ekleme).</summary>
    protected Task AddMilkPriceFrom(DateOnly from, decimal price) => F.WithDb(async (db, _) =>
    {
        var item = await db.PriceItems.Where(i => i.Code == "milk").Select(i => i.Id).SingleAsync();
        db.PriceVersions.Add(new MultiKoop.Api.Modules.Prices.Domain.PriceVersion
        { Id = Guid.CreateVersion7(), PriceItemId = item, Price = price, ValidFrom = TurkeyTime.StartOfDay(from), CreatedAt = F.Clock.GetUtcNow() });
        await db.SaveChangesAsync();
    });

    protected DateOnly Today => TurkeyTime.ToLocalDate(F.Clock.GetUtcNow());

    protected static object Rec(Guid household, DateOnly date, string session = "Morning", decimal kg = 23.5m, Guid? clientId = null,
        string source = "Manual", string? deviceReadingId = null, DateTimeOffset? measuredAt = null) =>
        new { clientId = clientId ?? Guid.NewGuid(), householdId = household, collectionDate = date, session, kg, measuredAt, source, deviceReadingId };

    protected Task<HttpResponseMessage> Post(ApiFactory.TestUser who, object record) => As(who).PostAsJsonAsync("/api/milk/records", record);

    protected async Task<JsonElement> Record(ApiFactory.TestUser who, Guid household, DateOnly date, string session = "Morning", decimal kg = 23.5m, Guid? clientId = null) =>
        (await Ok(await Post(who, Rec(household, date, session, kg, clientId)))).GetProperty("record");

    protected Task<HttpResponseMessage> Correct(ApiFactory.TestUser who, Guid recordId, decimal newKg, string? reason = "Tartı hatası") =>
        As(who).PostAsJsonAsync($"/api/milk/records/{recordId}/correct", new { newKg, reason });

    protected void NextTurkeyDay()
    {
        var now = F.Clock.GetUtcNow();
        var target = TurkeyTime.StartOfDay(TurkeyTime.ToLocalDate(now).AddDays(1)).AddHours(1);
        F.Clock.Advance(target - now);
    }

    protected async Task<List<LedgerEntry>> LedgerOf(Guid household) =>
        await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().Where(e => e.HouseholdId == household).OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync());

    protected async Task<List<MultiKoop.Api.Modules.Notifications.Notification>> MilkNotifications(Guid personUserId) =>
        await F.WithDb((db, _) => db.Notifications.AsNoTracking().Where(n => n.UserId == personUserId && n.Type.StartsWith("milk.")).OrderBy(n => n.CreatedAt).ToListAsync());

    protected async Task<Guid> RouteWith(string name, Guid[] households, ApiFactory.TestUser[] collectors, bool move = false)
    {
        var id = (await Ok(await As(Muh).PostAsJsonAsync("/api/milk/routes", new { name }))).GetProperty("id").GetGuid();
        await Ok(await As(Muh).PutAsJsonAsync($"/api/milk/routes/{id}/households", new { householdIds = households, moveFromOtherRoutes = move }));
        await Ok(await As(Muh).PutAsJsonAsync($"/api/milk/routes/{id}/collectors", new { userIds = collectors.Select(c => c.UserId) }));
        return id;
    }
}
