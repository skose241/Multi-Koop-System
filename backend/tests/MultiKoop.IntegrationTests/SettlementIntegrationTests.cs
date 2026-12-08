using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Services;
using MultiKoop.Api.Modules.Settlement.Domain;

namespace MultiKoop.IntegrationTests;

public sealed class SettlementIntegrationTests : LedgerTestBase
{
    private async Task<(ApiFactory.TestUser H, SettlementPeriod P1)> OneHouseholdWithActivity()
    {
        var h = await Farmer();
        await Milk(h.HouseholdId!.Value, 1000m, 10m);          // +10000
        await Charge(h.HouseholdId!.Value, 2m, 1250m);          // -2500
        return (h, (await Periods()).Single());
    }

    [DbFact]
    public async Task Prepare_then_approve_locks_the_period_and_carries_the_balance_to_the_next_period()
    {
        var (h, p1) = await OneHouseholdWithActivity();
        var payout = await As(Muh).PostAsJsonAsync("/api/settlement/payouts", new { householdId = h.HouseholdId, amount = 3000m, method = "Bank", description = "EFT" });
        Assert.Equal(4500m, (await Ok(payout)).GetProperty("remainingBalance").GetDecimal()); // 10000 - 2500 - 3000

        var draft = await Prepare(p1.Id);
        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        Assert.Equal(4500m, draft.GetProperty("totals").GetProperty("closingBalance").GetDecimal());

        // dönem bitmeden kapatılamaz
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(p1.Id, 1)).StatusCode);

        AdvancePast(p1);
        var approved = await Ok(await Approve(p1.Id, 1));
        Assert.Equal("Approved", approved.GetProperty("status").GetString());
        Assert.Equal(Board.UserId, await F.WithDb((db, _) => db.SettlementPeriods.Where(p => p.Id == p1.Id).Select(p => p.ClosedByUserId!.Value).SingleAsync()));

        var periods = await Periods();
        Assert.Equal(PeriodStatus.Closed, periods.First().Status);
        var p2 = periods[1];
        Assert.Equal(p1.EndDate.AddDays(1), p2.StartDate);

        // Artı bakiye de devredildi: yeni dönemin ilk kaydı, haneye alacak
        var carry = await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().SingleAsync(e => e.PeriodId == p2.Id && e.Category == LedgerCategory.CarryOver));
        Assert.Equal((h.HouseholdId, LedgerDirection.Credit, 4500m), (carry.HouseholdId, carry.Direction, carry.Amount));
        Assert.Equal(4500m, await Balance(h.HouseholdId!.Value));

        // kilitli döneme kayıt girilemez (uygulama ve veritabanı)
        var ex = await Assert.ThrowsAsync<ApiException>(() => Milk(h.HouseholdId!.Value, 1m, 1m, at: TurkeyTime.StartOfDay(p1.EndDate).AddHours(10)));
        Assert.Equal(ApiErrorCodes.PeriodClosed, ex.Code);
        var raw = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlAsync(
            $"INSERT INTO ledger_entries (id, household_id, period_id, occurred_at, direction, category, amount, source_module, source_record_id, source_revision, on_behalf_of_household_id, created_at) VALUES (gen_random_uuid(), {h.HouseholdId}, {p1.Id}, {TurkeyTime.StartOfDay(p1.EndDate).AddHours(1)}, 'Credit', 'MilkEarning', 5, 'Milk', gen_random_uuid(), 0, {h.HouseholdId}, now())")));
        Assert.Equal("MKP01", Pg(raw)?.SqlState);

        // onaylanmış hakediş satırları değiştirilemez; tekrar onay/hazırlama 409
        var edit = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("UPDATE settlement_lines SET closing_balance = 0")));
        Assert.Equal("MKP05", Pg(edit)?.SqlState);
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(p1.Id, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await As(Muh).PostAsync($"/api/settlement/periods/{p1.Id}/prepare", null)).StatusCode);

        // ödeme (kısmi) yeni dönemde devreden alacağa karşı kaydedilir
        var p2Payout = await Ok(await As(Muh).PostAsJsonAsync("/api/settlement/payouts", new { householdId = h.HouseholdId, amount = 1500m, method = "Cash", description = (string?)null }));
        Assert.Equal(3000m, p2Payout.GetProperty("remainingBalance").GetDecimal());
    }

    [DbFact]
    public async Task Negative_balance_is_carried_as_a_debit_and_feeds_the_next_settlement()
    {
        var h = await Farmer();
        await Milk(h.HouseholdId!.Value, 100m, 10m);            // +1000
        await Charge(h.HouseholdId!.Value, 3m, 800m);           // -2400  => -1400
        var p1 = (await Periods()).Single();
        var draft = await Prepare(p1.Id);
        Assert.Equal(-1400m, draft.GetProperty("totals").GetProperty("closingBalance").GetDecimal());
        Assert.Equal(1400m, draft.GetProperty("totals").GetProperty("totalReceivable").GetDecimal());
        AdvancePast(p1);
        await Ok(await Approve(p1.Id, draft.GetProperty("revision").GetInt32()));

        var p2 = (await Periods())[1];
        var carry = await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().SingleAsync(e => e.PeriodId == p2.Id && e.Category == LedgerCategory.CarryOver));
        Assert.Equal((LedgerDirection.Debit, 1400m), (carry.Direction, carry.Amount));

        await Milk(h.HouseholdId!.Value, 300m, 10m);            // +3000 yeni dönem
        var d2 = await Prepare(p2.Id);
        var line = (await Ok(await As(Muh).GetAsync($"/api/settlement/periods/{p2.Id}/settlement"))).GetProperty("lines").GetProperty("items")[0];
        Assert.Equal(-1400m, line.GetProperty("carryIn").GetDecimal());
        Assert.Equal(3000m, line.GetProperty("milkEarnings").GetDecimal());
        Assert.Equal(1600m, line.GetProperty("closingBalance").GetDecimal());
        Assert.Equal(1, d2.GetProperty("revision").GetInt32()); // her dönemin kendi taslağı: ilk hazırlama revizyon 1
    }

    [DbFact]
    public async Task Draft_can_be_recalculated_and_a_stale_draft_cannot_be_approved()
    {
        var (h, p1) = await OneHouseholdWithActivity();
        var d1 = await Prepare(p1.Id);
        Assert.Equal(1, d1.GetProperty("revision").GetInt32());
        Assert.False((await Ok(await As(Muh).GetAsync($"/api/settlement/periods/{p1.Id}/settlement"))).GetProperty("run").GetProperty("isStale").GetBoolean());

        await Milk(h.HouseholdId!.Value, 10m, 10m); // taslaktan sonra kayıt
        var view = await Ok(await As(Board).GetAsync($"/api/settlement/periods/{p1.Id}/settlement"));
        Assert.True(view.GetProperty("run").GetProperty("isStale").GetBoolean());

        AdvancePast(p1);
        var stale = await Approve(p1.Id, 1);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(ApiErrorCodes.StaleSettlementDraft, await ErrorCode(stale));
        Assert.Equal(PeriodStatus.Open, (await Periods()).First().Status); // geri alındı: kilitlenmedi
        Assert.Equal(0, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.Category == LedgerCategory.CarryOver)));

        var d2 = await Prepare(p1.Id);
        Assert.Equal(2, d2.GetProperty("revision").GetInt32());
        Assert.Equal(10100m - 2500m, d2.GetProperty("totals").GetProperty("closingBalance").GetDecimal());
        // eski revizyonla onay reddedilir (yönetim kurulu gördüğünden farklı taslağı kilitleyemez)
        var wrongRev = await Approve(p1.Id, 1);
        Assert.Equal(ApiErrorCodes.StaleSettlementDraft, await ErrorCode(wrongRev));
        await Ok(await Approve(p1.Id, 2));
    }

    [DbFact]
    public async Task Approve_requires_a_prepared_draft_and_earlier_periods_must_be_closed_first()
    {
        var (_, p1) = await OneHouseholdWithActivity();
        AdvancePast(p1);
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(p1.Id, 1)).StatusCode); // taslak yok

        // ikinci dönem de oluşsun (saat bir dönem daha ileri) ve P2 kapatılmaya çalışılsın
        var h2 = await Farmer();
        await Milk(h2.HouseholdId!.Value, 1m, 1m);
        var p2 = (await Periods()).Last();
        Assert.NotEqual(p1.Id, p2.Id);
        var d2 = await Prepare(p2.Id);
        AdvancePast(p2);
        var r = await Approve(p2.Id, d2.GetProperty("revision").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode); // P1 hâlâ açık
    }

    [DbFact]
    public async Task Prepare_and_approve_permissions_are_separate()
    {
        var (_, p1) = await OneHouseholdWithActivity();
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Board).PostAsync($"/api/settlement/periods/{p1.Id}/prepare", null)).StatusCode);
        var d = await Prepare(p1.Id);
        AdvancePast(p1);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Muh).PostAsJsonAsync($"/api/settlement/periods/{p1.Id}/approve", new { revision = d.GetProperty("revision").GetInt32() })).StatusCode);
        var farmer = await Farmer();
        Assert.Equal(HttpStatusCode.Forbidden, (await As(farmer).GetAsync("/api/settlement/periods")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(Board).GetAsync("/api/settlement/periods")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(Muh).GetAsync("/api/settlement/periods")).StatusCode);
    }

    [DbFact]
    public async Task Get_settlement_without_draft_is_404_and_periods_list_reports_run_state()
    {
        var (_, p1) = await OneHouseholdWithActivity();
        Assert.Equal(HttpStatusCode.NotFound, (await As(Muh).GetAsync($"/api/settlement/periods/{p1.Id}/settlement")).StatusCode);
        await Prepare(p1.Id);
        var list = await Ok(await As(Muh).GetAsync("/api/settlement/periods"));
        var item = list[0];
        Assert.Equal("Draft", item.GetProperty("runStatus").GetString());
        Assert.True(item.GetProperty("isCurrent").GetBoolean());
        Assert.False(item.GetProperty("hasEnded").GetBoolean());
    }

    [DbFact]
    public async Task Closing_blocks_waiting_inserts_database_level_race_and_nothing_slips_into_the_closed_period()
    {
        var (h, p1) = await OneHouseholdWithActivity();
        var d = await Prepare(p1.Id);
        AdvancePast(p1);
        var lateAt = TurkeyTime.StartOfDay(p1.EndDate).AddHours(12);

        // Kapatıcı işlem dönem satırını kilitlemiş (henüz commit etmemiş) gibi: eklemeler bekler, sonra reddedilir.
        await using var conn = new Npgsql.NpgsqlConnection(DbFactAttribute.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var cmd = new Npgsql.NpgsqlCommand("UPDATE settlement_periods SET status = 'Closed' WHERE id = @id", conn, tx))
        {
            cmd.Parameters.AddWithValue("id", p1.Id);
            await cmd.ExecuteNonQueryAsync();
        }
        var racing = Task.Run(() => Milk(h.HouseholdId!.Value, 5m, 5m, at: lateAt));
        await Task.Delay(700);
        Assert.False(racing.IsCompleted); // paylaşımlı kilit nedeniyle bekliyor
        await tx.CommitAsync();
        var ex = await Assert.ThrowsAsync<ApiException>(() => racing);
        Assert.Equal(ApiErrorCodes.PeriodClosed, ex.Code);
        Assert.Equal(2, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.PeriodId == p1.Id)));
        _ = d;
    }

    [DbFact]
    public async Task Insert_in_flight_during_close_makes_the_approval_fail_instead_of_losing_the_entry()
    {
        var (h, p1) = await OneHouseholdWithActivity();
        var d = await Prepare(p1.Id);
        AdvancePast(p1);

        // Devam eden (commit edilmemiş) bir ekleme dönem satırını paylaşımlı kilitlemiş durumda.
        await using var conn = new Npgsql.NpgsqlConnection(DbFactAttribute.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var cmd = new Npgsql.NpgsqlCommand(@"INSERT INTO ledger_entries (id, household_id, period_id, occurred_at, direction, category, amount, source_module, source_record_id, source_revision, on_behalf_of_household_id, created_at)
VALUES (gen_random_uuid(), @h, @p, @t, 'Credit', 'MilkEarning', 77, 'Milk', gen_random_uuid(), 0, @h, now())", conn, tx))
        {
            cmd.Parameters.AddWithValue("h", h.HouseholdId!.Value);
            cmd.Parameters.AddWithValue("p", p1.Id);
            cmd.Parameters.AddWithValue("t", TurkeyTime.StartOfDay(p1.EndDate).AddHours(12));
            await cmd.ExecuteNonQueryAsync();
        }
        var approving = Approve(p1.Id, d.GetProperty("revision").GetInt32());
        await Task.Delay(700);
        Assert.False(approving.IsCompleted); // kilidi bekliyor
        await tx.CommitAsync();

        var response = await approving;
        Assert.Equal(ApiErrorCodes.StaleSettlementDraft, await ErrorCode(response)); // kaçan kayıt yok: onay reddedildi
        Assert.Equal(PeriodStatus.Open, (await Periods()).First().Status);
        // yeniden hazırlayıp onaylayınca 77 TL de hakedişe girer
        var d2 = await Prepare(p1.Id);
        Assert.Equal(7500m + 77m, d2.GetProperty("totals").GetProperty("closingBalance").GetDecimal());
        await Ok(await Approve(p1.Id, d2.GetProperty("revision").GetInt32()));
    }

    [DbFact]
    public async Task Parallel_appends_racing_with_the_close_never_leak_into_the_closed_period()
    {
        var h = await Farmer();
        await Milk(h.HouseholdId!.Value, 100m, 10m);
        var p1 = (await Periods()).Single();
        AdvancePast(p1);
        var late = TurkeyTime.StartOfDay(p1.EndDate).AddHours(15);

        var appends = Enumerable.Range(0, 24).Select(i => Task.Run(async () =>
        {
            await Task.Delay(i * 25);
            try { await Milk(h.HouseholdId!.Value, 1m, 1m, at: late); return true; }
            catch (ApiException ex) when (ex.Code == ApiErrorCodes.PeriodClosed) { return false; }
        })).ToList();

        var closer = Task.Run(async () =>
        {
            for (var attempt = 0; attempt < 40; attempt++)
            {
                var d = await Prepare(p1.Id);
                var r = await Approve(p1.Id, d.GetProperty("revision").GetInt32());
                if (r.IsSuccessStatusCode) return true;
                Assert.Equal(ApiErrorCodes.StaleSettlementDraft, await ErrorCode(r));
            }
            return false;
        });

        var accepted = (await Task.WhenAll(appends)).Count(x => x);
        Assert.True(await closer);

        // Değişmez: kapanan dönemdeki defter, onaylanan hakedişle birebir aynı; devir kaydı kapanış bakiyesine eşit.
        await F.WithDb(async (db, _) =>
        {
            var entries = await db.LedgerEntries.AsNoTracking().Where(e => e.PeriodId == p1.Id).ToListAsync();
            var closing = entries.Sum(e => e.SignedAmount);
            var line = await db.SettlementLines.AsNoTracking().SingleAsync(l => db.SettlementRuns.Any(r => r.Id == l.RunId && r.PeriodId == p1.Id));
            Assert.Equal(line.ClosingBalance, closing);
            Assert.Equal(1000m + accepted, closing);
            Assert.Equal(1 + accepted, entries.Count);
            var carry = await db.LedgerEntries.AsNoTracking().SingleAsync(e => e.Category == LedgerCategory.CarryOver);
            Assert.Equal(closing, carry.Amount);
        });
    }

    [DbFact]
    public async Task Period_start_day_change_affects_only_future_periods()
    {
        var h = await Farmer();
        await Milk(h.HouseholdId!.Value, 10m, 10m);
        var p1 = (await Periods()).Single();

        var settings = await Ok(await As(Board).PutAsJsonAsync("/api/settlement/settings", new { startDay = 15 }));
        Assert.Equal(15, settings.GetProperty("startDay").GetInt32());
        Assert.False(settings.GetProperty("isDefault").GetBoolean());
        var after = (await Periods()).Single();
        Assert.Equal((p1.StartDate, p1.EndDate), (after.StartDate, after.EndDate)); // mevcut dönem değişmedi

        // sonraki dönem yeni ayara göre oluşur: önceki bitişin ertesi günü başlar, sonraki 15'ine kadar sürer (geçiş dönemi)
        var preview = (DateOnly.Parse(settings.GetProperty("nextPeriodStart").GetString()!), DateOnly.Parse(settings.GetProperty("nextPeriodEnd").GetString()!));
        Assert.Equal(p1.EndDate.AddDays(1), preview.Item1);
        Assert.Equal(PeriodCalendar.After(p1.EndDate, 15).End, preview.Item2);

        var d = await Prepare(p1.Id);
        AdvancePast(p1);
        await Ok(await Approve(p1.Id, d.GetProperty("revision").GetInt32()));
        var periods = await Periods();
        Assert.Equal((p1.StartDate, p1.EndDate, PeriodStatus.Closed), (periods[0].StartDate, periods[0].EndDate, periods[0].Status));
        Assert.Equal((preview.Item1, preview.Item2), (periods[1].StartDate, periods[1].EndDate));
    }

    [DbFact]
    public async Task Period_settings_are_validated_and_only_board_can_change_them()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Muh).PutAsJsonAsync("/api/settlement/settings", new { startDay = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Ss).PutAsJsonAsync("/api/settlement/settings", new { startDay = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).PutAsJsonAsync("/api/settlement/settings", new { startDay = 29 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).PutAsJsonAsync("/api/settlement/settings", new { startDay = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(Muh).GetAsync("/api/settlement/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(Board).PutAsJsonAsync("/api/settlement/settings", new { startDay = 5 })).StatusCode);
        var log = await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(a => a.Operation == "SetPeriodStartDayCommand" && a.Success && a.ActorUserId == Board.UserId).OrderByDescending(a => a.OccurredAt).FirstAsync());
        Assert.Contains("StartDay", log.Changes); // eski/yeni değer audit'te
    }

    [DbFact]
    public async Task Payouts_cannot_exceed_balance_are_idempotent_and_can_be_reversed()
    {
        var h = await Farmer();
        await Milk(h.HouseholdId!.Value, 100m, 10m); // 1000
        var request = Guid.NewGuid();
        object Body(decimal amount, Guid? id = null) => new { householdId = h.HouseholdId, amount, method = "Cash", description = "Elden", requestId = id };

        Assert.Equal(HttpStatusCode.Conflict, (await As(Muh).PostAsJsonAsync("/api/settlement/payouts", Body(1000.01m))).StatusCode);
        var first = await Ok(await As(Muh).PostAsJsonAsync("/api/settlement/payouts", Body(400m, request)));
        Assert.Equal(600m, first.GetProperty("remainingBalance").GetDecimal());
        var repeat = await Ok(await As(Muh).PostAsJsonAsync("/api/settlement/payouts", Body(400m, request)));
        Assert.True(repeat.GetProperty("alreadyExisted").GetBoolean());
        Assert.Equal(600m, repeat.GetProperty("remainingBalance").GetDecimal());
        Assert.Equal(1, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.Category == LedgerCategory.Payout)));
        Assert.Equal(HttpStatusCode.Conflict, (await As(Muh).PostAsJsonAsync("/api/settlement/payouts", Body(500m, request))).StatusCode); // aynı istek farklı tutar

        var entry = await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().SingleAsync(e => e.Category == LedgerCategory.Payout));
        Assert.Equal((LedgerDirection.Debit, LedgerPaymentMethod.Cash, 400m), (entry.Direction, entry.PaymentMethod!.Value, entry.Amount));

        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync("/api/settlement/payouts", Body(0m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync("/api/settlement/payouts", Body(10.005m))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(h).PostAsJsonAsync("/api/settlement/payouts", Body(10m))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Board).PostAsJsonAsync("/api/settlement/payouts", Body(10m))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Ss).PostAsJsonAsync("/api/settlement/payouts", Body(10m))).StatusCode);

        await Ok(await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{entry.Id}/reverse", new { reason = "Yanlış kişiye" }));
        Assert.Equal(1000m, await Balance(h.HouseholdId!.Value));

        var log = await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(a => a.Operation == "RecordPayoutCommand" && a.Success && a.OnBehalfOfHouseholdId == h.HouseholdId).OrderBy(a => a.OccurredAt).FirstAsync());
        Assert.Equal((Muh.UserId, h.HouseholdId), (log.ActorUserId, log.OnBehalfOfHouseholdId));
    }

    [DbFact]
    public async Task Failed_approval_is_audited_as_failure_and_successful_one_with_actor()
    {
        var (_, p1) = await OneHouseholdWithActivity();
        var d = await Prepare(p1.Id);
        await Approve(p1.Id, d.GetProperty("revision").GetInt32()); // dönem bitmedi: 409
        AdvancePast(p1);
        await Ok(await Approve(p1.Id, d.GetProperty("revision").GetInt32()));
        var logs = await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(a => a.Operation == "ApproveSettlementCommand" && a.ActorUserId == Board.UserId).OrderBy(a => a.OccurredAt).ToListAsync());
        Assert.Equal([false, true], logs.Select(l => l.Success));
    }
}
