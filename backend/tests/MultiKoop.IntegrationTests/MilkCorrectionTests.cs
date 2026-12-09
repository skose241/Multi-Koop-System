using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 3: düzeltme (okunan değer değişmez, geçmiş satırları, yetki kuralı, cari ters kayıt) ve hakediş uçtan uca.</summary>
public sealed class MilkCorrectionTests : MilkTestBase
{
    [DbFact]
    public async Task Correction_keeps_the_read_value_stores_history_and_rewrites_the_ledger_with_a_reversal()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var rec = await Record(Collector, hh, Today, "Morning", 23.5m);
        var id = rec.GetProperty("id").GetGuid();

        var fixedRec = await Ok(await Correct(Collector, id, 24m, "Tartı yanlış okundu"));
        Assert.Equal((23.5m, 24m, 24m, 1), (fixedRec.GetProperty("readKg").GetDecimal(), fixedRec.GetProperty("correctedKg").GetDecimal(), fixedRec.GetProperty("kg").GetDecimal(), fixedRec.GetProperty("revision").GetInt32()));

        var corr = await F.WithDb((db, _) => db.MilkCorrections.AsNoTracking().SingleAsync(c => c.MilkRecordId == id));
        Assert.Equal((1, 23.5m, 24m, "Tartı yanlış okundu", Collector.UserId), (corr.Revision, corr.OldKg, corr.NewKg, corr.Reason, corr.CorrectedByUserId));

        // cari: orijinal + ters kayıt (Debit, orijinaline bağlı) + yeni revizyon (Credit); net = yeni değer
        var entries = await LedgerOf(hh);
        Assert.Equal(3, entries.Count);
        var original = entries.Single(e => e.SourceRevision == 0 && e.SourceModule == LedgerSources.Milk);
        var reversal = entries.Single(e => e.ReversesEntryId == original.Id);
        var revised = entries.Single(e => e.SourceRevision == 1 && e.SourceModule == LedgerSources.Milk);
        Assert.Equal((LedgerDirection.Debit, 470m), (reversal.Direction, reversal.Amount));
        Assert.Equal((LedgerDirection.Credit, 480m, 24m, 20m), (revised.Direction, revised.Amount, revised.Quantity, revised.UnitPrice));
        Assert.Equal(original.PeriodId, reversal.PeriodId);
        Assert.Equal(original.PeriodId, revised.PeriodId);
        Assert.Equal(480m, await Balance(hh));

        // bildirim
        var notes = await MilkNotifications(farmer.UserId);
        Assert.Equal(2, notes.Count);
        Assert.Contains("düzeltildi: 23,5 → 24,0 kg", notes[1].Body);

        // ikinci düzeltme (muhasebe, başka gün): zincir tutarlı, yalnızca son revizyon geçerli
        NextTurkeyDay();
        await Ok(await Correct(Muh, id, 20m, "Çiftçi itirazı"));
        Assert.Equal(400m, await Balance(hh));
        Assert.Equal(5, (await LedgerOf(hh)).Count);
        var detail = await Ok(await As(Muh).GetAsync($"/api/milk/records/{id}"));
        Assert.Equal(2, detail.GetProperty("corrections").GetArrayLength());
        Assert.Equal(23.5m, detail.GetProperty("record").GetProperty("readKg").GetDecimal());
        Assert.Equal(400m, detail.GetProperty("amount").GetDecimal());
        Assert.Equal(20m, detail.GetProperty("unitPrice").GetDecimal());

        // audit: işlemi yapan ve adına yapılan hane ayrı
        var audit = await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(a => a.Operation == "CorrectMilkRecordCommand" && a.ActorUserId == Muh.UserId).SingleAsync());
        Assert.Equal(hh, audit.OnBehalfOfHouseholdId);
        Assert.Equal("Çiftçi itirazı", audit.Note);
    }

    [DbFact]
    public async Task The_correction_keeps_the_original_price_snapshot_even_if_a_new_price_appears()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var id = (await Record(Collector, hh, Today)).GetProperty("id").GetGuid();
        await AddMilkPriceFrom(Today.AddDays(-1), 30m); // geriye dönük yeni fiyat (test kurulumu)
        await Ok(await Correct(Collector, id, 10m));
        var revised = (await LedgerOf(hh)).Single(e => e.SourceRevision == 1 && e.SourceModule == LedgerSources.Milk);
        Assert.Equal((20m, 200m), (revised.UnitPrice, revised.Amount));
    }

    [DbFact]
    public async Task Collector_corrects_only_own_records_and_only_on_the_same_turkey_day()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var mine = (await Record(Collector, hh, Today, "Morning")).GetProperty("id").GetGuid();
        // başka toplayıcı düzeltemez
        var other = await Correct(Collector2, mine, 25m);
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
        Assert.Contains("muhasebe", (await Body(other)).GetProperty("detail").GetString(), StringComparison.OrdinalIgnoreCase);
        // gerekçe zorunlu / aynı değer / sınır dışı
        Assert.Equal(HttpStatusCode.BadRequest, (await Correct(Collector, mine, 25m, reason: null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Correct(Collector, mine, 25m, reason: "  ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Correct(Collector, mine, 25m, reason: "ab")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Correct(Collector, mine, 23.5m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Correct(Collector, mine, 0m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Correct(Collector, mine, 2001m)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Correct(Collector, Guid.NewGuid(), 25m)).StatusCode);
        Assert.Equal(0, await F.WithDb((db, _) => db.MilkCorrections.CountAsync()));

        Assert.Equal(HttpStatusCode.OK, (await Correct(Collector, mine, 25m)).StatusCode); // kendi + aynı gün
        NextTurkeyDay();
        var late = await Correct(Collector, mine, 26m);
        Assert.Equal(HttpStatusCode.Forbidden, late.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Correct(Muh, mine, 26m)).StatusCode); // muhasebe her zaman (dönem açıkken)
        Assert.Equal(26m * Price, await Balance(hh));
    }

    [DbFact]
    public async Task Collector_corrects_within_the_collection_day_or_the_entry_day_but_not_after_both_have_passed()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        // dünkü süt bugün girildi: bugün düzeltilebilir (giriş günü penceresi)
        var yesterday = (await Record(Collector, hh, Today.AddDays(-1), "Evening")).GetProperty("id").GetGuid();
        Assert.True((await Ok(await As(Collector).GetAsync($"/api/milk/records/{yesterday}"))).GetProperty("canCorrect").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await Correct(Collector, yesterday, 25m)).StatusCode);
        // bugünkü süt: toplama günü içinde düzeltilebilir
        var today = (await Record(Collector, hh, Today, "Morning")).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await Correct(Collector, today, 25m)).StatusCode);

        // ertesi gün: dünkü kayıt dün girilmişti, toplama günü de geçti -> toplayıcı düzeltemez; muhasebe düzeltir
        var other = (await Record(Collector, hh, Today.AddDays(-1), "Morning")).GetProperty("id").GetGuid();
        NextTurkeyDay();
        Assert.Equal(HttpStatusCode.Forbidden, (await Correct(Collector, other, 25m)).StatusCode);
        Assert.False((await Ok(await As(Collector).GetAsync($"/api/milk/records/{other}"))).GetProperty("canCorrect").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await Correct(Muh, other, 25m)).StatusCode);
    }

    [DbFact]
    public async Task Database_requires_the_revision_to_grow_by_exactly_one_with_a_correction_and_not_at_all_otherwise()
    {
        var farmer = await Farmer();
        var id = (await Record(Collector, farmer.HouseholdId!.Value, Today)).GetProperty("id").GetGuid();
        await Ok(await Correct(Collector, id, 19m)); // revision 1
        foreach (var sql in new[]
        {
            "UPDATE milk_records SET revision = revision + 5",                                      // yalnız revizyon atlatma
            "UPDATE milk_records SET revision = revision - 1",                                      // geri alma
            "UPDATE milk_records SET revision = revision + 1",                                      // düzeltme alanı yok
            "UPDATE milk_records SET corrected_kg = 5",                                             // revizyon artmadan düzeltme
            "UPDATE milk_records SET corrected_kg = 5, last_corrected_at = now(), revision = revision + 2", // 1'den fazla atlama
        })
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(sql)));
            Assert.Equal("MKP08", Pg(ex)?.SqlState);
        }
        // meşru düzeltme biçimi geçer
        Assert.Equal(1, await F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("UPDATE milk_records SET corrected_kg = 18, last_corrected_at = now(), revision = revision + 1")));
    }

    [DbFact]
    public async Task The_other_roles_cannot_correct()
    {
        var farmer = await Farmer();
        var id = (await Record(Collector, farmer.HouseholdId!.Value, Today)).GetProperty("id").GetGuid();
        foreach (var who in new[] { Board, Ss, Cashier, farmer })
            Assert.Equal(HttpStatusCode.Forbidden, (await Correct(who, id, 30m)).StatusCode);
    }

    [DbFact]
    public async Task Correction_in_a_closed_period_is_rejected_even_for_accounting()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var id = (await Record(Collector, hh, Today)).GetProperty("id").GetGuid();
        var p1 = (await Periods()).Single();
        var draft = await Prepare(p1.Id);
        AdvancePast(p1);
        await Ok(await Approve(p1.Id, draft.GetProperty("revision").GetInt32()));

        var r = await Correct(Muh, id, 30m);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(ApiErrorCodes.PeriodClosed, await ErrorCode(r));
        Assert.Equal(0, await F.WithDb((db, _) => db.MilkCorrections.CountAsync()));
        Assert.False((await Ok(await As(Muh).GetAsync($"/api/milk/records/{id}"))).GetProperty("canCorrect").GetBoolean());
        Assert.True((await Ok(await As(Muh).GetAsync($"/api/milk/records/{id}"))).GetProperty("isPeriodClosed").GetBoolean());
    }

    [DbFact]
    public async Task Farmer_sees_the_correction_as_Duzeltme_kaydi_without_the_staff_reason()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var id = (await Record(Collector, hh, Today)).GetProperty("id").GetGuid();
        await Ok(await Correct(Collector, id, 19m, "Gizli personel gerekçesi"));

        var statement = await Ok(await As(farmer).GetAsync($"/api/ledger/households/{hh}/statement"));
        var items = statement.GetProperty("entries").GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(items, e => e.GetProperty("description").GetString() == "Düzeltme kaydı");
        Assert.DoesNotContain("Gizli personel gerekçesi", statement.GetRawText());

        var detail = await Ok(await As(farmer).GetAsync($"/api/milk/records/{id}"));
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("corrections")[0].GetProperty("reason").ValueKind);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("record").GetProperty("collectorName").ValueKind);
        Assert.DoesNotContain("Gizli personel gerekçesi", detail.GetRawText());
        // personel gerekçeyi görür
        Assert.Equal("Gizli personel gerekçesi", (await Ok(await As(Muh).GetAsync($"/api/milk/records/{id}"))).GetProperty("corrections")[0].GetProperty("reason").GetString());
    }

    [DbFact]
    public async Task Milk_ledger_entries_cannot_be_reversed_from_the_ledger_screen()
    {
        var farmer = await Farmer();
        var rec = await Record(Collector, farmer.HouseholdId!.Value, Today);
        var entry = (await LedgerOf(farmer.HouseholdId!.Value)).Single();
        var r = await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{entry.Id}/reverse", new { reason = "yanlış" });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Single(await LedgerOf(farmer.HouseholdId!.Value));
        Assert.Equal(rec.GetProperty("kg").GetDecimal() * Price, await Balance(farmer.HouseholdId!.Value));
    }

    [DbFact]
    public async Task Database_protects_the_read_value_and_the_correction_history()
    {
        var farmer = await Farmer();
        var id = (await Record(Collector, farmer.HouseholdId!.Value, Today)).GetProperty("id").GetGuid();
        await Ok(await Correct(Collector, id, 19m));
        foreach (var sql in new[] { "UPDATE milk_records SET read_kg = 1", "UPDATE milk_records SET collector_user_id = gen_random_uuid()", "DELETE FROM milk_records", "UPDATE milk_records SET household_id = gen_random_uuid()" })
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(sql)));
            Assert.Equal("MKP08", Pg(ex)?.SqlState);
        }
        foreach (var sql in new[] { "UPDATE milk_corrections SET new_kg = 1", "DELETE FROM milk_corrections", "TRUNCATE milk_corrections" })
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(sql)));
            Assert.Equal("MKP09", Pg(ex)?.SqlState);
        }
        // hücre tekilliği ve istemci UUID'si veritabanı kısıtıyla da korunur
        var dup = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO milk_records (id, client_id, household_id, collection_date, session, read_kg, source, revision, collector_user_id, is_off_route, measured_at, created_at) " +
            "SELECT gen_random_uuid(), gen_random_uuid(), household_id, collection_date, session, 5, 'Manual', 0, collector_user_id, false, now(), now() FROM milk_records")));
        Assert.Equal("23505", Pg(dup)?.SqlState);
    }

    // ---- Hakediş uçtan uca ----

    [DbFact]
    public async Task Milk_records_flow_into_the_settlement_draft_and_close_with_a_carry_over()
    {
        var a = await Farmer(); var b = await Farmer();
        var ha = a.HouseholdId!.Value; var hb = b.HouseholdId!.Value;
        await Record(Collector, ha, Today, "Morning", 100m);                  // 2000
        var eve = (await Record(Collector, ha, Today, "Evening", 50m)).GetProperty("id").GetGuid(); // 1000
        await Record(Collector, hb, Today, "Morning", 40m);                   // 800
        await Ok(await Correct(Collector, eve, 60m));                         // 1200 (2000 + 1200 = 3200)
        await Charge(hb, 1m, 300m);                                           // b: kesinti 300
        var p1 = (await Periods()).Single();

        var draft = await Prepare(p1.Id);
        var totals = draft.GetProperty("totals");
        Assert.Equal(3200m + 800m, totals.GetProperty("milkEarnings").GetDecimal());
        Assert.Equal(300m, totals.GetProperty("deductions").GetDecimal());
        var lines = (await Ok(await As(Muh).GetAsync($"/api/settlement/periods/{p1.Id}/settlement"))).GetProperty("lines").GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(3200m, lines.Single(l => l.GetProperty("householdId").GetGuid() == ha).GetProperty("milkEarnings").GetDecimal());
        Assert.Equal(500m, lines.Single(l => l.GetProperty("householdId").GetGuid() == hb).GetProperty("closingBalance").GetDecimal());

        // mutabakat aynı sayıları verir; süt kayıtları ile cari kg uyumludur
        var rec = await Ok(await As(Board).GetAsync($"/api/milk/reconciliation?periodId={p1.Id}"));
        var rows = rec.GetProperty("rows").GetProperty("items").EnumerateArray().ToList();
        var ra = rows.Single(r => r.GetProperty("householdId").GetGuid() == ha);
        Assert.Equal((2, 160m, 160m, 3200m, false), (ra.GetProperty("recordCount").GetInt32(), ra.GetProperty("totalKg").GetDecimal(), ra.GetProperty("ledgerKg").GetDecimal(),
            ra.GetProperty("milkEarnings").GetDecimal(), ra.GetProperty("hasDifference").GetBoolean()));
        Assert.Equal(500m, rows.Single(r => r.GetProperty("householdId").GetGuid() == hb).GetProperty("closingBalance").GetDecimal());

        AdvancePast(p1);
        await Ok(await Approve(p1.Id, draft.GetProperty("revision").GetInt32()));
        var p2 = (await Periods())[1];
        var carry = await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().Where(e => e.PeriodId == p2.Id && e.Category == LedgerCategory.CarryOver).ToListAsync());
        Assert.Equal(3200m, carry.Single(c => c.HouseholdId == ha).Amount);
        Assert.Equal(500m, carry.Single(c => c.HouseholdId == hb).Amount);
    }

    [DbFact]
    public async Task A_correction_after_the_draft_makes_the_draft_stale_and_the_new_draft_is_correct()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var id = (await Record(Collector, hh, Today, "Morning", 10m)).GetProperty("id").GetGuid();
        var p1 = (await Periods()).Single();
        var d1 = await Prepare(p1.Id);
        await Ok(await Correct(Muh, id, 12m));
        AdvancePast(p1);
        var stale = await Approve(p1.Id, d1.GetProperty("revision").GetInt32());
        Assert.Equal(ApiErrorCodes.StaleSettlementDraft, await ErrorCode(stale));
        var d2 = await Prepare(p1.Id);
        Assert.Equal(240m, d2.GetProperty("totals").GetProperty("milkEarnings").GetDecimal());
        await Ok(await Approve(p1.Id, d2.GetProperty("revision").GetInt32()));
    }
}
