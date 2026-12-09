using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Veterinary.Services;

namespace MultiKoop.IntegrationTests;

/// <summary>
/// Faz 4 (veteriner) entegrasyon testleri tabanı. Paylaşılan test veritabanında çalışır: her test KENDİ veterinerini, hanesini ve küpe numaralarını üretir,
/// başka testlerin verisine bağımlı olmaz ve veteriner tablolarını temizlemez. Hatırlatma işçisi kapalıdır; testler işleyiciyi doğrudan çağırır.
/// </summary>
public abstract class VetTestBase : LedgerTestBase
{
    protected ApiFactory.TestUser Vet = null!, Vet2 = null!;

    protected override ApiFactory CreateFactory() => new(new Dictionary<string, string?> { ["Vet:Reminders:Enabled"] = "false" });

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        if (string.IsNullOrWhiteSpace(DbFactAttribute.ConnectionString)) return;
        Vet = await F.CreateUser(["veterinarian"]);
        Vet2 = await F.CreateUser(["veterinarian"]);
    }

    protected static string NewTag() => "TR" + Random.Shared.NextInt64(100_000_000, 999_999_999);

    protected DateOnly Today => TurkeyTime.ToLocalDate(F.Clock.GetUtcNow());

    protected async Task<Guid> Item(ApiFactory.TestUser vet, string name, string kind, string unit, decimal price) =>
        (await Ok(await As(vet).PostAsJsonAsync("/api/vet/price-items", new { name, kind, unit, price }))).GetProperty("id").GetGuid();

    protected Task<Guid> Visit(ApiFactory.TestUser vet, decimal price = 100m) => Item(vet, "Muayene " + Guid.NewGuid().ToString("N")[..6], "Service", "Service", price);
    protected Task<Guid> Drug(ApiFactory.TestUser vet, decimal price = 50m) => Item(vet, "İlaç " + Guid.NewGuid().ToString("N")[..6], "Medicine", "Package", price);

    protected async Task<(Guid Id, string Tag)> Animal(ApiFactory.TestUser vet, Guid? household = null, Guid? customer = null, string? tag = null, string species = "Cattle")
    {
        tag ??= NewTag();
        var body = await Ok(await As(vet).PostAsJsonAsync("/api/vet/animals", new { earTag = tag, species, sex = "Female", ownerHouseholdId = household, ownerCustomerId = customer }));
        return (body.GetProperty("id").GetGuid(), body.GetProperty("earTag").GetString()!);
    }

    protected async Task<Guid> Customer(ApiFactory.TestUser vet, string name = "Müşteri")
    {
        var phone = ApiFactory.NewPhone();
        return (await Ok(await As(vet).PostAsJsonAsync("/api/vet/customers", new { name, phone, village = "Köy" }))).GetProperty("id").GetGuid();
    }

    protected static object Line(Guid itemId, decimal qty, decimal? unitPrice = null) => new { priceItemId = itemId, quantity = qty, unitPrice };

    protected Task<HttpResponseMessage> PostRecord(ApiFactory.TestUser vet, Guid? household, Guid? customer, object[] lines, Guid[]? animals = null, string description = "Tedavi",
        DateOnly? nextCheck = null, string? nextKind = null, string? internalNote = null, DateTimeOffset? performedAt = null, Guid? requestId = null) =>
        As(vet).PostAsJsonAsync("/api/vet/records", new
        {
            requestId = requestId ?? Guid.NewGuid(), householdId = household, customerId = customer, performedAt, description, internalNote,
            nextCheckDate = nextCheck, nextCheckKind = nextKind, animalIds = animals, lines,
        });

    /// <summary>İşlem girer; ayrıntıyı (VetRecordDetailDto) döner.</summary>
    protected async Task<JsonElement> Rec(ApiFactory.TestUser vet, Guid? household, Guid? customer, object[] lines, Guid[]? animals = null, string description = "Tedavi",
        DateOnly? nextCheck = null, string? nextKind = null, string? internalNote = null, DateTimeOffset? performedAt = null) =>
        (await Ok(await PostRecord(vet, household, customer, lines, animals, description, nextCheck, nextKind, internalNote, performedAt))).GetProperty("record");

    protected static Guid IdOf(JsonElement detail) => detail.GetProperty("summary").GetProperty("id").GetGuid();
    protected static decimal Dec(JsonElement e, string prop) => e.GetProperty(prop).GetDecimal();

    protected Task<HttpResponseMessage> PostPayment(ApiFactory.TestUser vet, Guid? household, Guid? customer, decimal amount, Guid? requestId = null, object[]? allocations = null, string method = "Cash") =>
        As(vet).PostAsJsonAsync("/api/vet/payments", new { requestId = requestId ?? Guid.NewGuid(), householdId = household, customerId = customer, amount, method, allocations });

    protected async Task<JsonElement> Pay(ApiFactory.TestUser vet, Guid? household, Guid? customer, decimal amount, object[]? allocations = null) =>
        (await Ok(await PostPayment(vet, household, customer, amount, null, allocations))).GetProperty("payment");

    protected async Task<JsonElement> GetRecord(ApiFactory.TestUser who, Guid id) => await Ok(await As(who).GetAsync($"/api/vet/records/{id}"));

    protected static JsonElement SummaryOf(JsonElement detail) => detail.GetProperty("summary");

    protected Task<int> LedgerCount() => F.WithDb((db, _) => db.LedgerEntries.CountAsync());

    protected async Task<List<MultiKoop.Api.Modules.Notifications.Notification>> VetNotifications(Guid userId) =>
        await F.WithDb((db, _) => db.Notifications.AsNoTracking().Where(n => n.UserId == userId && n.Type == "vet.reminder").OrderBy(n => n.CreatedAt).ToListAsync());

    protected async Task<int> RunReminders()
    {
        using var scope = F.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IVetReminderProcessor>().ProcessDue(CancellationToken.None);
    }

    /// <summary>Saati verilen ana (UTC) getirir (yalnızca ileri).</summary>
    protected void AdvanceTo(DateTimeOffset target)
    {
        var now = F.Clock.GetUtcNow();
        if (target > now) F.Clock.Advance(target - now);
    }

    protected Task<MultiKoop.Api.Modules.Veterinary.Domain.VetReminder?> ReminderOf(Guid recordId) =>
        F.WithDb((db, _) => db.VetReminders.AsNoTracking().FirstOrDefaultAsync(r => r.RecordId == recordId));
}
