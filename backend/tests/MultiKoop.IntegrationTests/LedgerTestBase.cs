using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Services;
using Npgsql;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 2 entegrasyon testleri tabanı: defter/dönem tabloları her testte temizlenir (tetikleyiciler yalnızca test sırasında geçici kapatılır).</summary>
public abstract class LedgerTestBase : IAsyncLifetime
{
    protected ApiFactory F = null!;
    protected ApiFactory.TestUser Muh = null!, Board = null!, Ss = null!, Cashier = null!;

    protected virtual ApiFactory CreateFactory() => new();

    public virtual async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(DbFactAttribute.ConnectionString)) return;
        F = CreateFactory();
        F.CreateClient(); // başlat: migration + seed
        await ResetLedger();
        Muh = await F.CreateUser(["accounting"]);
        Board = await F.CreateUser(["board"]);
        Ss = await F.CreateUser(["system-owner"]);
        Cashier = await F.CreateUser(["cashier"]);
    }

    public async Task DisposeAsync() { if (F is not null) await F.DisposeAsync(); }

    protected Task ResetLedger() => F.WithDb(async (db, _) =>
    {
        await db.Database.ExecuteSqlRawAsync(@"
ALTER TABLE ledger_entries DISABLE TRIGGER USER;
ALTER TABLE settlement_lines DISABLE TRIGGER USER;
ALTER TABLE settlement_runs DISABLE TRIGGER USER;
ALTER TABLE settlement_periods DISABLE TRIGGER USER;
DELETE FROM ledger_entries;
DELETE FROM settlement_lines;
DELETE FROM settlement_runs;
DELETE FROM settlement_periods;
DELETE FROM period_settings;
ALTER TABLE ledger_entries ENABLE TRIGGER USER;
ALTER TABLE settlement_lines ENABLE TRIGGER USER;
ALTER TABLE settlement_runs ENABLE TRIGGER USER;
ALTER TABLE settlement_periods ENABLE TRIGGER USER;");
    });

    /// <summary>
    /// Belirteç GERÇEK saatle üretilir: testler <c>F.Clock</c>'u haftalarca ileri alır, uygulamanın JWT doğrulaması ise sistem saatini kullanır
    /// (ileri tarihli belirteç "henüz geçerli değil" sayılırdı).
    /// </summary>
    protected HttpClient As(ApiFactory.TestUser u)
    {
        var client = F.CreateClient();
        using var scope = F.Services.CreateScope();
        var version = scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(x => x.Id == u.UserId).Select(x => x.TokenVersion).Single();
        var jwt = new MultiKoop.Api.Common.Security.JwtTokenService(F.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<MultiKoop.Api.Common.Security.JwtOptions>>(), TimeProvider.System);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", jwt.CreateAccessToken(u.UserId, version, out _));
        return client;
    }

    protected static async Task<JsonElement> Body(HttpResponseMessage r) => await AccessTests.Json(r);

    protected static async Task<JsonElement> Ok(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    protected static async Task<string> ErrorCode(HttpResponseMessage r) => (await Body(r)).GetProperty("code").GetString()!;

    /// <summary>ILedger'a açık transaction içinde (komutların audit transaction'ı gibi) yazar.</summary>
    protected async Task<LedgerAppendResult> Append(LedgerAppendRequest request)
    {
        using var scope = F.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        var result = await scope.ServiceProvider.GetRequiredService<ILedger>().Append(request, default);
        await tx.CommitAsync();
        return result;
    }

    protected Task<LedgerAppendResult> Milk(Guid household, decimal kg, decimal price, DateTimeOffset? at = null, Guid? source = null) =>
        Append(LedgerAppendRequest.ForQuantity(household, LedgerDirection.Credit, LedgerCategory.MilkEarning, LedgerUnit.Kg, kg, price,
            LedgerSources.Milk, source ?? Guid.NewGuid(), occurredAt: at));

    protected Task<LedgerAppendResult> Charge(Guid household, decimal bags, decimal price, DateTimeOffset? at = null) =>
        Append(LedgerAppendRequest.ForQuantity(household, LedgerDirection.Debit, LedgerCategory.ModuleCharge, LedgerUnit.Bag, bags, price,
            LedgerSources.Feed, Guid.NewGuid(), occurredAt: at));

    protected Task<ApiFactory.TestUser> Farmer() => F.CreateUser([], withHousehold: true);

    protected Task<List<SettlementPeriod>> Periods() => F.WithDb((db, _) => db.SettlementPeriods.AsNoTracking().OrderBy(p => p.StartDate).ToListAsync());

    /// <summary>Saati, verilen dönemin bitişinden sonraki güne (öğlen, Türkiye) alır.</summary>
    protected void AdvancePast(SettlementPeriod period)
    {
        var target = MultiKoop.Api.Common.TurkeyTime.StartOfDay(period.EndDate.AddDays(1)).AddHours(9);
        var now = F.Clock.GetUtcNow();
        if (target > now) F.Clock.Advance(target - now);
    }

    protected async Task<JsonElement> Prepare(Guid periodId) => await Ok(await As(Muh).PostAsync($"/api/settlement/periods/{periodId}/prepare", null));

    protected Task<HttpResponseMessage> Approve(Guid periodId, int revision) =>
        As(Board).PostAsJsonAsync($"/api/settlement/periods/{periodId}/approve", new { revision });

    protected async Task<decimal> Balance(Guid household, ApiFactory.TestUser? who = null)
    {
        var r = await Ok(await As(who ?? Muh).GetAsync($"/api/ledger/households/{household}/balance"));
        return r.GetProperty("current").GetProperty("closingBalance").GetDecimal();
    }

    protected static PostgresException? Pg(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException) if (e is PostgresException pg) return pg;
        return null;
    }
}
