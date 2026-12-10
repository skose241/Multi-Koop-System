using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Services;

namespace MultiKoop.IntegrationTests;

public sealed class LedgerIntegrationTests : LedgerTestBase
{
    [DbFact]
    public async Task Ledger_is_append_only_at_the_database_level()
    {
        var h = await Farmer();
        var id = (await Milk(h.HouseholdId!.Value, 100m, 18.5m)).EntryId;

        foreach (var sql in new[]
        {
            "UPDATE ledger_entries SET amount = 1",
            "DELETE FROM ledger_entries",
            "TRUNCATE ledger_entries",
        })
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(sql)));
            Assert.Equal("MKP04", Pg(ex)?.SqlState);
        }

        var amount = await F.WithDb((db, _) => db.LedgerEntries.Where(e => e.Id == id).Select(e => e.Amount).SingleAsync());
        Assert.Equal(1850m, amount);
    }

    [DbFact]
    public async Task Entry_carries_snapshot_actor_household_source_and_period()
    {
        var h = await Farmer();
        var source = Guid.NewGuid();
        var r = await Milk(h.HouseholdId!.Value, 123.456m, 18.5m, source: source);
        var e = await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().SingleAsync(x => x.Id == r.EntryId));
        Assert.Equal((LedgerUnit.Kg, 123.456m, 18.5m, 2283.94m), (e.Unit, e.Quantity, e.UnitPrice, e.Amount)); // 2283,936 -> 2283,94
        Assert.Equal((LedgerSources.Milk, source, LedgerDirection.Credit), (e.SourceModule, e.SourceRecordId, e.Direction));
        Assert.Equal(h.HouseholdId, e.OnBehalfOfHouseholdId);
        var period = (await Periods()).Single();
        Assert.Equal(period.Id, e.PeriodId);
        Assert.Equal(PeriodStatus.Open, period.Status);
    }

    [DbFact]
    public async Task Same_source_record_is_idempotent_and_conflicting_payload_is_rejected()
    {
        var h = await Farmer();
        var source = Guid.NewGuid();
        var first = await Milk(h.HouseholdId!.Value, 100m, 18m, source: source);
        var again = await Milk(h.HouseholdId!.Value, 100m, 18m, source: source);
        Assert.False(first.AlreadyExisted);
        Assert.True(again.AlreadyExisted);
        Assert.Equal(first.EntryId, again.EntryId);

        var ex = await Assert.ThrowsAsync<ApiException>(() => Milk(h.HouseholdId!.Value, 101m, 18m, source: source));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal(1, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.SourceRecordId == source)));

        // Revizyon ayrı kayıttır (düzeltilmiş yeni hal).
        var rev = await Append(LedgerAppendRequest.ForQuantity(h.HouseholdId!.Value, LedgerDirection.Credit, LedgerCategory.MilkEarning, LedgerUnit.Kg, 101m, 18m,
            LedgerSources.Milk, source, sourceRevision: 1));
        Assert.False(rev.AlreadyExisted);
    }

    [DbFact]
    public async Task Concurrent_identical_appends_create_exactly_one_row()
    {
        var h = await Farmer();
        var source = Guid.NewGuid();
        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Milk(h.HouseholdId!.Value, 50m, 20m, source: source)));
        Assert.Equal(1, results.Count(r => !r.AlreadyExisted));
        Assert.Single(results.Select(r => r.EntryId).Distinct());
        Assert.Equal(1, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.SourceRecordId == source)));
    }

    [DbFact]
    public async Task Veterinary_source_is_rejected_by_the_ledger()
    {
        var h = await Farmer();
        var ex = await Assert.ThrowsAsync<ApiException>(() => Append(new LedgerAppendRequest(h.HouseholdId!.Value, LedgerDirection.Debit,
            LedgerCategory.ModuleCharge, 10m, "Vet", Guid.NewGuid())));
        Assert.Equal(400, ex.StatusCode);
    }

    [DbFact]
    public async Task Reversal_is_a_linked_opposite_entry_and_an_entry_can_be_reversed_only_once()
    {
        var h = await Farmer();
        var original = (await Charge(h.HouseholdId!.Value, 2m, 640m)).EntryId; // borç 1280
        Assert.Equal(-1280m, await Balance(h.HouseholdId!.Value));

        var r = await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{original}/reverse", new { reason = "Yanlış girildi" });
        var reversalId = (await Ok(r)).GetProperty("id").GetGuid();
        Assert.Equal(0m, await Balance(h.HouseholdId!.Value));

        var rev = await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().SingleAsync(e => e.Id == reversalId));
        Assert.Equal((original, LedgerDirection.Credit, LedgerCategory.ModuleCharge, 1280m, 2m, 640m), (rev.ReversesEntryId, rev.Direction, rev.Category, rev.Amount, rev.Quantity, rev.UnitPrice));
        Assert.Contains("Yanlış girildi", rev.Description);

        // iki kez ters çevrilemez; ters kayıt tekrar ters çevrilemez
        var again = await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{original}/reverse", new { reason = "Yine" });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var reverseTheReversal = await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{reversalId}/reverse", new { reason = "Geri al" });
        Assert.Equal(HttpStatusCode.Conflict, reverseTheReversal.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{Guid.NewGuid()}/reverse", new { reason = "yok" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{original}/reverse", new { reason = "" })).StatusCode);

        // DB seviyesinde de: aynı kayıt için ikinci ters kayıt tekillik kısıtını ihlal eder
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlAsync(
            $"INSERT INTO ledger_entries (id, household_id, period_id, occurred_at, direction, category, amount, source_module, source_record_id, source_revision, on_behalf_of_household_id, reverses_entry_id, created_at) SELECT gen_random_uuid(), household_id, period_id, occurred_at, 'Credit', category, amount, 'Ledger', gen_random_uuid(), 0, household_id, {original}, now() FROM ledger_entries WHERE id = {original}")));
        Assert.Equal("23505", Pg(ex)?.SqlState);

        // yetkiler
        var farmerClient = As(h);
        Assert.Equal(HttpStatusCode.Forbidden, (await farmerClient.PostAsJsonAsync($"/api/ledger/entries/{original}/reverse", new { reason = "x yy" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Board).PostAsJsonAsync($"/api/ledger/entries/{original}/reverse", new { reason = "x yy" })).StatusCode);
    }

    [DbFact]
    public async Task Statement_scopes_own_household_for_farmers_and_all_households_for_financial_staff()
    {
        var a = await Farmer(); var b = await Farmer();
        await Milk(a.HouseholdId!.Value, 100m, 18m);
        await Charge(a.HouseholdId!.Value, 1m, 100m);
        await Milk(b.HouseholdId!.Value, 10m, 18m);

        var own = await Ok(await As(a).GetAsync($"/api/ledger/households/{a.HouseholdId}/statement"));
        Assert.Equal(2, own.GetProperty("entries").GetProperty("totalCount").GetInt32());
        Assert.Equal(1700m, own.GetProperty("summary").GetProperty("closingBalance").GetDecimal());
        Assert.Equal(1800m, own.GetProperty("summary").GetProperty("milkEarnings").GetDecimal());
        Assert.Equal(100m, own.GetProperty("summary").GetProperty("deductions").GetDecimal());

        Assert.Equal(HttpStatusCode.NotFound, (await As(a).GetAsync($"/api/ledger/households/{b.HouseholdId}/statement")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(a).GetAsync($"/api/ledger/households/{b.HouseholdId}/balance")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(a).GetAsync("/api/ledger/balances")).StatusCode);

        foreach (var staff in new[] { Muh, Board })
        {
            Assert.Equal(HttpStatusCode.OK, (await As(staff).GetAsync($"/api/ledger/households/{b.HouseholdId}/statement")).StatusCode);
            var all = await Ok(await As(staff).GetAsync("/api/ledger/balances?pageSize=100"));
            Assert.Equal(2, all.GetProperty("items").GetArrayLength());
        }
    }

    [DbFact]
    public async Task Social_and_non_financial_roles_cannot_see_ledger_or_settlement_data()
    {
        var h = await Farmer();
        await Milk(h.HouseholdId!.Value, 10m, 18m);
        var period = (await Periods()).Single();
        foreach (var who in new[] { Ss, Cashier })
        {
            var c = As(who);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync($"/api/ledger/households/{h.HouseholdId}/statement")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync($"/api/ledger/households/{h.HouseholdId}/balance")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/ledger/balances")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/settlement/periods")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/settlement/settings")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync($"/api/settlement/periods/{period.Id}/settlement")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync($"/api/settlement/periods/{period.Id}/prepare", null)).StatusCode);
        }
        // Sistem sahibi rolünde Faz 2 mali izinlerinin hiçbiri yok (yalnızca fiyat görme).
        var ssPerms = await F.WithDb((db, _) => db.RolePermissions.Where(rp => db.Roles.Any(r => r.Id == rp.RoleId && r.Key == "system-owner")).Select(rp => rp.PermissionCode).ToListAsync());
        Assert.DoesNotContain(ssPerms, PermissionCatalog.IsFinancial);
    }

    [DbFact]
    public async Task New_permissions_reached_existing_roles_through_the_migration()
    {
        var accounting = await F.WithDb((db, _) => db.RolePermissions.Where(rp => db.Roles.Any(r => r.Id == rp.RoleId && r.Key == "accounting")).Select(rp => rp.PermissionCode).ToListAsync());
        var board = await F.WithDb((db, _) => db.RolePermissions.Where(rp => db.Roles.Any(r => r.Id == rp.RoleId && r.Key == "board")).Select(rp => rp.PermissionCode).ToListAsync());
        Assert.Contains(Perm.Ledger.EntryReverse, accounting);
        Assert.Contains(Perm.Settlement.PeriodSettingsManage, board);
        Assert.DoesNotContain(Perm.Settlement.PeriodSettingsManage, accounting);
        Assert.DoesNotContain(Perm.Ledger.EntryReverse, board);
    }

    [DbFact]
    public async Task Statement_newest_first_is_the_exact_reverse_across_pages()
    {
        var h = await Farmer();
        for (var i = 1; i <= 5; i++) await Charge(h.HouseholdId!.Value, 1m, 10m * i);
        async Task<List<Guid>> Ids(string query) => (await Ok(await As(h).GetAsync($"/api/ledger/households/{h.HouseholdId}/statement?{query}")))
            .GetProperty("entries").GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();

        var oldest = await Ids("pageSize=10");
        Assert.Equal(5, oldest.Count);
        List<Guid> newest = [.. await Ids("pageSize=2&page=1&newestFirst=true"), .. await Ids("pageSize=2&page=2&newestFirst=true"), .. await Ids("pageSize=2&page=3&newestFirst=true")];
        Assert.Equal(Enumerable.Reverse(oldest), newest);
    }

    [DbFact]
    public async Task Statement_shows_actor_and_reversal_flags_and_pages_chronologically()
    {
        var h = await Farmer();
        var e1 = (await Charge(h.HouseholdId!.Value, 1m, 100m)).EntryId;
        await Milk(h.HouseholdId!.Value, 10m, 10m);
        await Ok(await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{e1}/reverse", new { reason = "hata" }));

        var page = await Ok(await As(Muh).GetAsync($"/api/ledger/households/{h.HouseholdId}/statement?pageSize=2&page=1"));
        Assert.Equal(3, page.GetProperty("entries").GetProperty("totalCount").GetInt32());
        var items = page.GetProperty("entries").GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        Assert.True(items[0].GetProperty("isReversed").GetBoolean());
        var last = (await Ok(await As(Muh).GetAsync($"/api/ledger/households/{h.HouseholdId}/statement?pageSize=2&page=2"))).GetProperty("entries").GetProperty("items")[0];
        Assert.Equal(e1, last.GetProperty("reversesEntryId").GetGuid());
        Assert.Equal(Muh.UserId, last.GetProperty("actorUserId").GetGuid());
        Assert.False(string.IsNullOrEmpty(last.GetProperty("actorName").GetString()));
    }

    [DbFact]
    public async Task Reverse_command_is_audited_with_actor_and_household()
    {
        var h = await Farmer();
        var id = (await Charge(h.HouseholdId!.Value, 1m, 100m)).EntryId;
        await Ok(await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{id}/reverse", new { reason = "Denetim testi" }));
        var log = await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(a => a.Operation == "ReverseLedgerEntryCommand" && a.OnBehalfOfHouseholdId == h.HouseholdId).SingleAsync());
        Assert.True(log.Success);
        Assert.Equal(Muh.UserId, log.ActorUserId);
        Assert.Equal("Denetim testi", log.Note);
    }
}
