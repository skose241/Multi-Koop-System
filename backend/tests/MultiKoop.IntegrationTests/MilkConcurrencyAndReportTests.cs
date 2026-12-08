using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 3: eşzamanlılık (hücre yarışı, düzeltme yarışı, dönem kapanışı yarışı) ve mutabakat raporu.</summary>
public sealed class MilkConcurrencyAndReportTests : MilkTestBase
{
    [DbFact]
    public async Task Concurrent_records_for_the_same_cell_yield_exactly_one_winner_and_409_for_the_rest()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var users = new[] { Collector, Collector2 };
        var tasks = Enumerable.Range(0, 8).Select(i => Post(users[i % 2], Rec(hh, Today, "Morning", 10m + i))).ToArray();
        var responses = await Task.WhenAll(tasks);
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        foreach (var r in responses.Where(r => r.StatusCode == HttpStatusCode.Conflict))
            Assert.Equal(ApiErrorCodes.MilkRecordExists, await ErrorCode(r));
        Assert.Equal(1, await F.WithDb((db, _) => db.MilkRecords.CountAsync(x => x.HouseholdId == hh)));
        Assert.Single(await LedgerOf(hh));
        Assert.Single(await MilkNotifications(farmer.UserId));
    }

    [DbFact]
    public async Task Concurrent_retries_with_the_same_client_id_create_one_record()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var id = Guid.NewGuid();
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Post(Collector, Rec(hh, Today, "Evening", 12m, id))));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var bodies = await Task.WhenAll(responses.Select(Body));
        Assert.Equal(1, bodies.Count(b => !b.GetProperty("alreadyExisted").GetBoolean()));
        Assert.Equal(1, await F.WithDb((db, _) => db.MilkRecords.CountAsync(x => x.ClientId == id)));
        Assert.Single(await LedgerOf(hh));
    }

    [DbFact]
    public async Task Overlapping_batches_in_opposite_order_do_not_deadlock()
    {
        var hs = new List<Guid>();
        for (var i = 0; i < 6; i++) hs.Add((await Farmer()).HouseholdId!.Value);
        object[] Items(IEnumerable<Guid> order, Guid[] clientIds) => order.Select((h, i) => Rec(h, Today, "Morning", 5m + i, clientIds[hs.IndexOf(h)])).ToArray();
        var ids = hs.Select(_ => Guid.NewGuid()).ToArray();
        var ids2 = hs.Select(_ => Guid.NewGuid()).ToArray();
        var t1 = As(Collector).PostAsJsonAsync("/api/milk/records/batch", new { items = Items(hs, ids) });
        var t2 = As(Collector2).PostAsJsonAsync("/api/milk/records/batch", new { items = Items(Enumerable.Reverse(hs), ids2) });
        var r = await Task.WhenAll(t1, t2);
        Assert.All(r, x => Assert.Equal(HttpStatusCode.OK, x.StatusCode));
        var bodies = await Task.WhenAll(r.Select(Body));
        // her hücreye tam bir yazım: toplam 6 yeni + 6 çakışma
        Assert.Equal(6, bodies.Sum(b => b.GetProperty("created").GetInt32()));
        Assert.Equal(6, bodies.Sum(b => b.GetProperty("conflicts").GetInt32()));
        Assert.Equal(6, await F.WithDb((db, _) => db.MilkRecords.CountAsync()));
    }

    [DbFact]
    public async Task Concurrent_corrections_are_serialised_and_the_ledger_stays_consistent()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var id = (await Record(Collector, hh, Today, "Morning", 10m)).GetProperty("id").GetGuid();
        var values = new[] { 11m, 12m, 13m, 14m, 15m, 16m };
        var responses = await Task.WhenAll(values.Select((v, i) => Correct(i % 2 == 0 ? Collector : Muh, id, v, $"deneme {i}")));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        var record = await F.WithDb((db, _) => db.MilkRecords.AsNoTracking().SingleAsync(r => r.Id == id));
        var corrections = await F.WithDb((db, _) => db.MilkCorrections.AsNoTracking().Where(c => c.MilkRecordId == id).OrderBy(c => c.Revision).ToListAsync());
        Assert.Equal(6, record.Revision);
        Assert.Equal([1, 2, 3, 4, 5, 6], corrections.Select(c => c.Revision));
        // geçmiş zinciri: her satırın eski değeri bir öncekinin yenisi
        Assert.Equal(10m, corrections[0].OldKg);
        for (var i = 1; i < corrections.Count; i++) Assert.Equal(corrections[i - 1].NewKg, corrections[i].OldKg);
        Assert.Equal(record.CorrectedKg, corrections[^1].NewKg);
        // defter: yalnızca SON revizyon net olarak geçerli
        var entries = await LedgerOf(hh);
        Assert.Equal(1 + 6 * 2, entries.Count);
        Assert.Equal(record.EffectiveKg * Price, await Balance(hh));
        Assert.Equal(6, entries.Count(e => e.ReversesEntryId != null));
    }

    [DbFact]
    public async Task Closing_the_period_and_recording_milk_race_never_leaks_a_record_into_a_closed_period()
    {
        for (var round = 0; round < 3; round++)
        {
            await ResetLedger();
            await ResetMilk();
            var farmer = await Farmer();
            var hh = farmer.HouseholdId!.Value;
            await Record(Collector, hh, Today, "Morning", 10m);
            var p1 = (await Periods()).Single();
            var draft = await Prepare(p1.Id);
            AdvancePast(p1);

            var other = await Farmer();
            var approve = Approve(p1.Id, draft.GetProperty("revision").GetInt32());
            var record = Post(Collector, Rec(other.HouseholdId!.Value, p1.EndDate, "Morning", 7m));
            var res = await Task.WhenAll(approve, record);
            var approveStatus = res[0].StatusCode; var recordStatus = res[1].StatusCode;

            var closed = (await Periods()).First().Status == PeriodStatus.Closed;
            if (approveStatus == HttpStatusCode.OK)
            {
                // kapanış kazandı: kayıt reddedilmiş olmalı, kilitli döneme hiçbir şey sızmamalı
                Assert.True(closed);
                Assert.Equal(HttpStatusCode.Conflict, recordStatus);
                Assert.Equal(ApiErrorCodes.PeriodClosed, await ErrorCode(res[1]));
                Assert.Equal(0, await F.WithDb((db, _) => db.MilkRecords.CountAsync(x => x.HouseholdId == other.HouseholdId)));
            }
            else
            {
                // kayıt kazandı: onay taslağın eski olduğunu görüp reddetti, dönem açık
                Assert.Equal(HttpStatusCode.Conflict, approveStatus);
                Assert.Equal(ApiErrorCodes.StaleSettlementDraft, await ErrorCode(res[0]));
                Assert.Equal(HttpStatusCode.OK, recordStatus);
                Assert.False(closed);
            }
            // her durumda: kapalı dönemdeki süt alacağı toplamı onaylı taslakla aynı
            if (closed)
            {
                var sum = await F.WithDb((db, _) => db.LedgerEntries.Where(e => e.PeriodId == p1.Id && e.Category == LedgerCategory.MilkEarning).SumAsync(e => e.Amount));
                Assert.Equal(200m, sum);
            }
        }
    }

    // ---- Mutabakat ----

    [DbFact]
    public async Task Reconciliation_report_and_excel_export_are_for_financial_roles_only()
    {
        var a = await Farmer(); var b = await Farmer();
        await F.WithDb(async (db, _) => { (await db.Households.SingleAsync(h => h.Id == b.HouseholdId)).DisplayName = "=HYPERLINK(\"http://x\")"; await db.SaveChangesAsync(); });
        await Record(Collector, a.HouseholdId!.Value, Today, "Morning", 100m);
        await Record(Collector, a.HouseholdId!.Value, Today, "Evening", 50.5m);
        await Record(Collector, b.HouseholdId!.Value, Today, "Morning", 10m);
        await Charge(a.HouseholdId!.Value, 1m, 100m);
        await Milk(b.HouseholdId!.Value, 5m, 20m); // kayıtsız cari süt alacağı (eski veri) -> fark işareti
        var p1 = (await Periods()).Single();

        var rep = await Ok(await As(Muh).GetAsync($"/api/milk/reconciliation?periodId={p1.Id}"));
        var rows = rep.GetProperty("rows").GetProperty("items").EnumerateArray().ToList();
        var ra = rows.Single(r => r.GetProperty("householdId").GetGuid() == a.HouseholdId);
        Assert.Equal((2, 150.5m, 3010m, 100m, 2910m, false), (ra.GetProperty("recordCount").GetInt32(), ra.GetProperty("totalKg").GetDecimal(), ra.GetProperty("milkEarnings").GetDecimal(),
            ra.GetProperty("deductions").GetDecimal(), ra.GetProperty("closingBalance").GetDecimal(), ra.GetProperty("hasDifference").GetBoolean()));
        var rb = rows.Single(r => r.GetProperty("householdId").GetGuid() == b.HouseholdId);
        Assert.Equal((10m, 15m, true), (rb.GetProperty("totalKg").GetDecimal(), rb.GetProperty("ledgerKg").GetDecimal(), rb.GetProperty("hasDifference").GetBoolean()));
        Assert.Equal(3010m + 300m, rep.GetProperty("totals").GetProperty("milkEarnings").GetDecimal());

        // yetki: yalnızca raporlar izni (muhasebe + YK)
        Assert.Equal(HttpStatusCode.OK, (await As(Board).GetAsync($"/api/milk/reconciliation?periodId={p1.Id}")).StatusCode);
        foreach (var who in new[] { Collector, Ss, Cashier, a })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).GetAsync($"/api/milk/reconciliation?periodId={p1.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).PostAsJsonAsync("/api/milk/reconciliation/export", new { periodId = p1.Id })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await As(Muh).GetAsync($"/api/milk/reconciliation?periodId={Guid.NewGuid()}")).StatusCode);

        // Excel
        var export = await As(Muh).PostAsJsonAsync("/api/milk/reconciliation/export", new { periodId = p1.Id });
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", export.Content.Headers.ContentType!.MediaType);
        Assert.Contains(".xlsx", export.Content.Headers.ContentDisposition!.FileNameStar ?? export.Content.Headers.ContentDisposition.FileName);
        await using var stream = await export.Content.ReadAsStreamAsync();
        using var wb = new XLWorkbook(stream);
        var ws = wb.Worksheet("Mutabakat");
        var headerRow = Enumerable.Range(1, 12).First(r => ws.Cell(r, 1).GetString() == "Üye No");
        Assert.Equal("Hakediş (kapanış)", ws.Cell(headerRow, 10).GetString());
        var rowA = Enumerable.Range(headerRow + 1, 20).First(r => ws.Cell(r, 1).GetString() == (F.WithDb((db, _) => db.Households.Where(h => h.Id == a.HouseholdId).Select(h => h.MemberNo).SingleAsync()).Result));
        Assert.Equal(150.5m, ws.Cell(rowA, 4).GetValue<decimal>());
        Assert.Equal(3010m, ws.Cell(rowA, 7).GetValue<decimal>());
        Assert.Equal(2910m, ws.Cell(rowA, 10).GetValue<decimal>());
        // Excel formül enjeksiyonu: "=" ile başlayan ad formül OLARAK yazılmaz
        var rowB = Enumerable.Range(headerRow + 1, 20).First(r => ws.Cell(r, 2).GetString().Contains("HYPERLINK"));
        Assert.False(ws.Cell(rowB, 2).HasFormula);
        // toplam satırı
        Assert.Contains(Enumerable.Range(headerRow + 1, 30), r => ws.Cell(r, 1).GetString() == "TOPLAM");
        // dışa aktarma audit'e yazıldı (kim indirdi)
        Assert.Equal(1, await F.WithDb((db, _) => db.AuditLogs.CountAsync(x => x.Operation == "ExportMilkReconciliationCommand" && x.ActorUserId == Muh.UserId)));
    }

    [DbFact]
    public async Task Reconciliation_search_filters_rows_but_the_totals_follow_the_filter()
    {
        var a = await Farmer(); var b = await Farmer();
        await Record(Collector, a.HouseholdId!.Value, Today, "Morning", 10m);
        await Record(Collector, b.HouseholdId!.Value, Today, "Morning", 20m);
        var p1 = (await Periods()).Single();
        var memberA = await F.WithDb((db, _) => db.Households.Where(h => h.Id == a.HouseholdId).Select(h => h.MemberNo).SingleAsync());
        var rep = await Ok(await As(Muh).GetAsync($"/api/milk/reconciliation?periodId={p1.Id}&search={memberA}"));
        Assert.Equal(1, rep.GetProperty("rows").GetProperty("totalCount").GetInt32());
        Assert.Equal(10m, rep.GetProperty("totals").GetProperty("totalKg").GetDecimal());
    }
}
