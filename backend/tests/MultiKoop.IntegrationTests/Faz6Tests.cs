using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Advance.Domain;
using MultiKoop.Api.Modules.Advance.Services;
using MultiKoop.Api.Modules.Cash.Domain;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 6: veresiye, avans, kasa. Yeni tablolar her testte temizlenir (kasa tetikleyicileri yalnızca burada geçici kapatılır).</summary>
public abstract class Faz6TestBase : LedgerTestBase
{
    protected ApiFactory.TestUser Cash = null!;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        if (F is null) return;
        await F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(@"
ALTER TABLE cash_movements DISABLE TRIGGER USER;
ALTER TABLE cash_days DISABLE TRIGGER USER;
DELETE FROM cash_movements;
DELETE FROM cash_days;
ALTER TABLE cash_movements ENABLE TRIGGER USER;
ALTER TABLE cash_days ENABLE TRIGGER USER;
DELETE FROM advance_requests;
DELETE FROM credit_sales;
DELETE FROM advance_settings;
DELETE FROM sms_outbox;"));
        Cash = Cashier;
    }

    protected static DateOnly TodayOf(ApiFactory F) => TurkeyTime.ToLocalDate(F.Clock.GetUtcNow());
    protected DateOnly Today => TurkeyTime.ToLocalDate(F.Clock.GetUtcNow());

    /// <summary>Fiş no verilmezse benzersiz üretilir (zorunlu alan); boş fiş no denemesi için "" verilir.</summary>
    protected Task<HttpResponseMessage> Sale(ApiFactory.TestUser who, Guid household, decimal amount, string? receipt = null, DateOnly? date = null, Guid? clientId = null) =>
        As(who).PostAsJsonAsync("/api/shop/credit-sales", new { clientId = clientId ?? Guid.NewGuid(), householdId = household, amount, receiptNo = receipt ?? $"T-{Guid.NewGuid():N}", description = (string?)null, saleDate = date });

    protected Task<HttpResponseMessage> RequestAdv(ApiFactory.TestUser who, Guid? household, decimal amount, Guid? clientId = null) =>
        As(who).PostAsJsonAsync("/api/advance/requests", new { clientId, householdId = household, amount, note = "test" });

    protected async Task<Guid> Requested(ApiFactory.TestUser farmer, decimal amount = 1000m) =>
        (await Ok(await RequestAdv(farmer, null, amount))).GetProperty("request").GetProperty("id").GetGuid();

    protected Task<HttpResponseMessage> Act(ApiFactory.TestUser who, Guid id, string action, object? body = null) =>
        As(who).PostAsJsonAsync($"/api/advance/requests/{id}/{action}", body ?? new { });

    protected async Task<Guid> ApprovedAdvance(ApiFactory.TestUser farmer, decimal amount = 1000m)
    {
        var id = await Requested(farmer, amount);
        await Ok(await Act(Muh, id, "approve"));
        return id;
    }

    protected async Task<JsonElement> OpenDay(decimal opening = 5000m) =>
        await Ok(await As(Cash).PostAsJsonAsync("/api/cash/days/open", new { openingAmount = opening, note = (string?)null }));

    protected Task<AdvanceRequest> Adv(Guid id) => F.WithDb((db, _) => db.AdvanceRequests.AsNoTracking().SingleAsync(a => a.Id == id));

    protected Task<int> Audits(Guid userId, string? op = null) =>
        F.WithDb((db, _) => db.AuditLogs.CountAsync(a => a.ActorUserId == userId && (op == null || a.Operation == op)));
}

public sealed class CreditSaleTests : Faz6TestBase
{
    [DbFact]
    public async Task Sale_writes_a_ledger_debit_and_is_idempotent_by_client_id()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var cid = Guid.NewGuid();
        var first = await Ok(await Sale(Cashier, hh, 250.50m, "F-1", clientId: cid));
        Assert.False(first.GetProperty("alreadyExisted").GetBoolean());
        var again = await Ok(await Sale(Cashier, hh, 250.50m, "F-1", clientId: cid));
        Assert.True(again.GetProperty("alreadyExisted").GetBoolean());
        Assert.Equal(first.GetProperty("sale").GetProperty("id").GetGuid(), again.GetProperty("sale").GetProperty("id").GetGuid());
        Assert.Equal("client_id_conflict", await ErrorCode(await Sale(Cashier, hh, 99m, "F-1", clientId: cid)));

        var entry = Assert.Single(await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().Where(e => e.HouseholdId == hh).ToListAsync()));
        Assert.Equal((LedgerDirection.Debit, LedgerCategory.ModuleCharge, LedgerSources.Shop, 250.50m), (entry.Direction, entry.Category, entry.SourceModule, entry.Amount));
        Assert.Equal(-250.50m, await Balance(hh));
    }

    [DbFact]
    public async Task Sale_rules_amount_receipt_household_and_backdate()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        Assert.Equal(HttpStatusCode.BadRequest, (await Sale(Cashier, hh, 0m)).StatusCode);
        await Ok(await Sale(Cashier, hh, 10m, "A-7"));
        Assert.Equal("receipt_no_exists", await ErrorCode(await Sale(Cashier, hh, 10m, " a-7 ")));
        Assert.Equal(HttpStatusCode.BadRequest, (await Sale(Cashier, hh, 10m, "")).StatusCode); // fiş no zorunlu
        Assert.Equal(HttpStatusCode.BadRequest, (await Sale(Cashier, hh, 10m, "   ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Cashier).PostAsJsonAsync("/api/shop/credit-sales",
            new { clientId = Guid.NewGuid(), householdId = hh, amount = 10m, receiptNo = (string?)null, description = (string?)null, saleDate = (DateOnly?)null })).StatusCode);
        await Ok(await Sale(Cashier, hh, 10m, "A-8", Today.AddDays(-2)));
        Assert.Equal("shop_backdate_limit", await ErrorCode(await Sale(Cashier, hh, 10m, null, Today.AddDays(-3))));
        Assert.Equal(HttpStatusCode.BadRequest, (await Sale(Cashier, hh, 10m, null, Today.AddDays(1))).StatusCode);

        await F.WithDb((db, _) => db.Households.Where(h => h.Id == hh).ExecuteUpdateAsync(s => s.SetProperty(h => h.Status, HouseholdStatus.Inactive)));
        Assert.Equal(HttpStatusCode.Conflict, (await Sale(Cashier, hh, 10m)).StatusCode);
    }

    [DbFact]
    public async Task Receipt_no_is_unique_per_household_and_sale_year()
    {
        var hh = (await Farmer()).HouseholdId!.Value;
        var other = (await Farmer()).HouseholdId!.Value;
        var id = (await Ok(await Sale(Cashier, hh, 10m, "1712-01"))).GetProperty("sale").GetProperty("id").GetGuid();
        Assert.Equal("receipt_no_exists", await ErrorCode(await Sale(Cashier, hh, 10m, "1712-01")));
        await Ok(await Sale(Cashier, other, 10m, "1712-01"));
        // Numara yıl içermez: geçen yılın aynı numaralı fişi bu yılki satışı engellemez.
        await F.WithDb((db, _) => db.CreditSales.Where(s => s.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SaleDate, Today.AddYears(-1))));
        await Ok(await Sale(Cashier, hh, 10m, "1712-01"));
        Assert.Equal("receipt_no_exists", await ErrorCode(await Sale(Cashier, hh, 10m, "1712-01")));
    }

    [DbFact]
    public async Task Cancel_reverses_in_the_ledger_cashier_same_day_only_and_frees_the_receipt_no()
    {
        var hh = (await Farmer()).HouseholdId!.Value;
        var other = await F.CreateUser(["cashier"]);
        var id = (await Ok(await Sale(Cashier, hh, 100m, "R-1"))).GetProperty("sale").GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Forbidden, (await As(other).PostAsJsonAsync($"/api/shop/credit-sales/{id}/cancel", new { reason = "yanlış" })).StatusCode); // başkasının satışı
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Cashier).PostAsJsonAsync($"/api/shop/credit-sales/{id}/cancel", new { reason = "" })).StatusCode);
        var cancelled = await Ok(await As(Cashier).PostAsJsonAsync($"/api/shop/credit-sales/{id}/cancel", new { reason = "yanlış giriş" }));
        Assert.True(cancelled.GetProperty("isCancelled").GetBoolean());
        Assert.Equal(0m, await Balance(hh));
        Assert.Equal(HttpStatusCode.Conflict, (await As(Cashier).PostAsJsonAsync($"/api/shop/credit-sales/{id}/cancel", new { reason = "tekrar" })).StatusCode);
        await Ok(await Sale(Cashier, hh, 100m, "R-1")); // iptal edilen fişin numarası yeniden kullanılabilir

        // ertesi gün kasiyer iptal edemez, muhasebe edebilir
        var id2 = (await Ok(await Sale(Cashier, hh, 40m, "R-2"))).GetProperty("sale").GetProperty("id").GetGuid();
        F.Clock.Advance(TimeSpan.FromHours(30));
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Cashier).PostAsJsonAsync($"/api/shop/credit-sales/{id2}/cancel", new { reason = "geç" })).StatusCode);
        await Ok(await As(Muh).PostAsJsonAsync($"/api/shop/credit-sales/{id2}/cancel", new { reason = "muhasebe düzeltmesi" }));
    }

    [DbFact]
    public async Task Unauthorized_sale_is_403_and_not_in_audit_and_list_filters_work()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var before = await Audits(farmer.UserId);
        Assert.Equal(HttpStatusCode.Forbidden, (await Sale(farmer, hh, 10m)).StatusCode);
        Assert.Equal(before, await Audits(farmer.UserId));

        await Ok(await Sale(Cashier, hh, 30m, "L-1"));
        await Ok(await Sale(Cashier, hh, 20m, "L-2"));
        var list = await Ok(await As(Cashier).GetAsync($"/api/shop/credit-sales?householdId={hh}"));
        Assert.Equal(2, list.GetProperty("activeCount").GetInt32());
        Assert.Equal(50m, list.GetProperty("activeTotal").GetDecimal());
        Assert.Equal(HttpStatusCode.Forbidden, (await As(farmer).GetAsync("/api/shop/credit-sales")).StatusCode);

        var statement = await Ok(await As(Muh).GetAsync($"/api/ledger/households/{hh}/statement?source=Shop"));
        Assert.Contains("Veresiye alışveriş", statement.GetRawText());
    }
}

public sealed class AdvanceFlowTests : Faz6TestBase
{
    [DbFact]
    public async Task Full_flow_request_approve_pay_writes_cash_outflow_and_a_cash_payout_and_lowers_the_balance()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        await Milk(hh, 100m, 20m); // +2000
        var id = await Requested(farmer, 750m);
        var detail = await Ok(await As(Muh).GetAsync($"/api/advance/requests/{id}"));
        Assert.Equal(2000m, detail.GetProperty("context").GetProperty("balance").GetProperty("milkEarnings").GetDecimal());

        await Ok(await Act(Muh, id, "approve"));
        Assert.Equal("cash_day_not_open", await ErrorCode(await Act(Cashier, id, "pay")));
        Assert.Equal(0, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.SourceModule == LedgerSources.Advance && e.SourceRecordId == id)));
        await OpenDay(5000m);
        var paid = await Ok(await Act(Cashier, id, "pay"));
        Assert.Equal(4250m, paid.GetProperty("expectedCashAfter").GetDecimal());
        Assert.Equal("Paid", paid.GetProperty("advance").GetProperty("status").GetString());

        var entry = await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().SingleAsync(e => e.SourceModule == LedgerSources.Advance && e.SourceRecordId == id));
        Assert.Equal((LedgerDirection.Debit, LedgerCategory.Payout, LedgerPaymentMethod.Cash, 750m), (entry.Direction, entry.Category, entry.PaymentMethod, entry.Amount));
        Assert.Equal(1250m, await Balance(hh)); // 2000 - 750

        // Hakedişte kapanış bakiyesini düşürür
        var p = (await Periods()).Single();
        var draft = await Prepare(p.Id);
        Assert.Equal(1250m, draft.GetProperty("totals").GetProperty("closingBalance").GetDecimal());
        var statement = await Ok(await As(Muh).GetAsync($"/api/ledger/households/{hh}/statement"));
        Assert.Contains("Avans ödemesi", statement.GetRawText());
    }

    [DbFact]
    public async Task Request_rules_one_open_per_household_idempotency_and_on_behalf()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var cid = Guid.NewGuid();
        var first = await Ok(await RequestAdv(farmer, null, 500m, cid));
        var again = await Ok(await RequestAdv(farmer, null, 500m, cid));
        Assert.True(again.GetProperty("alreadyExisted").GetBoolean());
        Assert.Equal(first.GetProperty("request").GetProperty("id").GetGuid(), again.GetProperty("request").GetProperty("id").GetGuid());
        Assert.Equal("advance_open_exists", await ErrorCode(await RequestAdv(farmer, null, 100m)));
        Assert.Equal(HttpStatusCode.BadRequest, (await RequestAdv(await Farmer(), null, 0m)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RequestAdv(farmer, Guid.NewGuid(), 10m)).StatusCode); // başka haneye vekâleten: izin yok

        // personel çiftçi adına açar; kim adına audit'e yazılır
        var other = await Farmer();
        var onBehalf = await Ok(await RequestAdv(Cashier, other.HouseholdId, 300m));
        Assert.True(onBehalf.GetProperty("request").GetProperty("requestedOnBehalf").GetBoolean());
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(a => a.ActorUserId == Cashier.UserId && a.OnBehalfOfHouseholdId == other.HouseholdId && a.Operation == "RequestAdvanceCommand")));
        Assert.Equal(HttpStatusCode.BadRequest, (await RequestAdv(Cashier, null, 100m)).StatusCode); // personel hane vermeli

        // sonuçlanınca yeni talep açılabilir
        await Ok(await Act(Muh, first.GetProperty("request").GetProperty("id").GetGuid(), "reject", new { reason = "yetersiz" }));
        await Ok(await RequestAdv(farmer, null, 100m));
    }

    [DbFact]
    public async Task Approve_reject_rules_authorization_and_self_approval_flag_and_filter()
    {
        var farmer = await Farmer();
        var id = await Requested(farmer);
        var before = await Audits(farmer.UserId, "ApproveAdvanceCommand");
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(farmer, id, "approve")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Cashier, id, "approve")).StatusCode);
        Assert.Equal(before, await Audits(farmer.UserId, "ApproveAdvanceCommand")); // reddedilen istek audit'e girmez

        Assert.Equal(HttpStatusCode.BadRequest, (await Act(Muh, id, "reject", new { reason = "" })).StatusCode);
        var rejected = await Ok(await Act(Muh, id, "reject", new { reason = "Bu ay olmaz" }));
        Assert.Equal("Rejected", rejected.GetProperty("status").GetString());
        Assert.Equal("advance_invalid_state", await ErrorCode(await Act(Muh, id, "approve")));

        // kendi hanesine ait talebi onaylayan muhasebeci
        var selfApprover = await F.CreateUser(["accounting"], withHousehold: true);
        var mine = (await Ok(await RequestAdv(selfApprover, selfApprover.HouseholdId, 200m))).GetProperty("request").GetProperty("id").GetGuid();
        var approved = await Ok(await Act(selfApprover, mine, "approve"));
        Assert.True(approved.GetProperty("selfApproved").GetBoolean());
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(a => a.ActorUserId == selfApprover.UserId && a.Operation == "ApproveAdvanceCommand" && a.IsSelfApproval)));

        var normal = await Farmer();
        var nid = await Requested(normal, 100m);
        await Ok(await Act(Muh, nid, "approve"));
        var flagged = await Ok(await As(Muh).GetAsync("/api/advance/requests?selfApprovedOnly=true"));
        var ids = flagged.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(mine, ids);
        Assert.DoesNotContain(nid, ids);
    }

    [DbFact]
    public async Task Cancel_rules_and_lists_visibility()
    {
        var farmer = await Farmer();
        var id = await Requested(farmer);
        var stranger = await Farmer();
        Assert.Equal(HttpStatusCode.NotFound, (await Act(stranger, id, "cancel")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(stranger).GetAsync($"/api/advance/requests/{id}")).StatusCode);
        var cancelled = await Ok(await Act(farmer, id, "cancel", new { reason = "vazgeçtim" }));
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());

        // ödenen avans iptal edilemez
        var paidId = await ApprovedAdvance(farmer, 100m);
        await OpenDay();
        await Ok(await Act(Cashier, paidId, "pay"));
        Assert.Equal("advance_invalid_state", await ErrorCode(await Act(farmer, paidId, "cancel")));

        var mine = await Ok(await As(farmer).GetAsync("/api/advance/requests"));
        Assert.All(mine.GetProperty("items").EnumerateArray(), x => Assert.Equal(farmer.HouseholdId, x.GetProperty("householdId").GetGuid()));
        Assert.Equal(JsonValueKind.Null, (await Ok(await As(farmer).GetAsync($"/api/advance/requests/{paidId}"))).GetProperty("context").ValueKind); // çiftçi karar bağlamını görmez
    }

    [DbFact]
    public async Task Double_payment_and_parallel_pay_are_prevented_by_the_lock()
    {
        var farmer = await Farmer();
        var id = await ApprovedAdvance(farmer, 400m);
        await OpenDay(1000m);
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Act(Cashier, id, "pay")));
        Assert.Equal(1, results.Count(r => r.IsSuccessStatusCode));
        Assert.All(results.Where(r => !r.IsSuccessStatusCode), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(1, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.SourceModule == LedgerSources.Advance && e.SourceRecordId == id)));
        Assert.Equal(1, await F.WithDb((db, _) => db.CashMovements.CountAsync(m => m.AdvanceRequestId == id)));
        Assert.Equal("advance_invalid_state", await ErrorCode(await Act(Cashier, id, "pay")));
    }

    [DbFact]
    public async Task Expired_advance_cannot_be_paid_and_the_job_expires_it_notifies_and_audits()
    {
        var farmer = await Farmer();
        var id = await ApprovedAdvance(farmer, 300m);
        F.Clock.Advance((await Adv(id)).ExpiresAt!.Value - F.Clock.GetUtcNow() + TimeSpan.FromMinutes(1));
        await OpenDay();
        Assert.Equal("advance_expired", await ErrorCode(await Act(Cashier, id, "pay")));

        using (var scope = F.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<IAdvanceExpiryProcessor>().ProcessDue(default));
        using (var scope = F.Services.CreateScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<IAdvanceExpiryProcessor>().ProcessDue(default)); // tekrar güvenli
        var a = await Adv(id);
        Assert.Equal(AdvanceStatus.Expired, a.Status);
        Assert.NotNull(a.ExpiredAt);
        Assert.True(await F.WithDb((db, _) => db.Notifications.AnyAsync(n => n.UserId == farmer.UserId && n.Type == "advance.expired")));
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(l => l.Operation == "AvansSureDolumu" && l.OnBehalfOfHouseholdId == farmer.HouseholdId)));
        Assert.Equal("advance_invalid_state", await ErrorCode(await Act(Cashier, id, "pay")));
        await Ok(await RequestAdv(farmer, null, 100m)); // yeni talep açılabilir
    }

    [DbFact]
    public async Task Pay_before_expiry_wins_and_the_job_leaves_paid_advances_alone()
    {
        var farmer = await Farmer();
        var id = await ApprovedAdvance(farmer, 300m);
        await OpenDay();
        await Ok(await Act(Cashier, id, "pay"));
        F.Clock.Advance(TimeSpan.FromDays(30));
        using var scope = F.Services.CreateScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<IAdvanceExpiryProcessor>().ProcessDue(default));
        Assert.Equal(AdvanceStatus.Paid, (await Adv(id)).Status);
    }

    [DbFact]
    public async Task Expiry_setting_is_managed_by_the_board_and_applies_to_later_approvals()
    {
        Assert.Equal(7, (await Ok(await As(Muh).GetAsync("/api/advance/settings"))).GetProperty("expiryDays").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Cashier).PutAsJsonAsync("/api/advance/settings", new { expiryDays = 3 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).PutAsJsonAsync("/api/advance/settings", new { expiryDays = 0 })).StatusCode);
        await Ok(await As(Board).PutAsJsonAsync("/api/advance/settings", new { expiryDays = 2 }));
        var farmer = await Farmer();
        var id = await ApprovedAdvance(farmer);
        var a = await Adv(id);
        Assert.Equal(MultiKoop.Api.Modules.Advance.AdvanceRules.ExpiresAt(a.DecidedAt!.Value, 2), a.ExpiresAt);
    }

    [DbFact]
    public async Task Notifications_follow_the_household_channel_and_fall_back_to_in_app_when_the_sms_quota_is_full()
    {
        var app = await Farmer();
        var id = await Requested(app);
        await Ok(await Act(Muh, id, "approve"));
        var n = Assert.Single(await F.WithDb((db, _) => db.Notifications.AsNoTracking().Where(x => x.UserId == app.UserId && x.Type == "advance.approved").ToListAsync()));
        Assert.Contains("1.000,00", n.Body); // uygulama içi metin tutarı gösterir; push metni türden üretilir (birim testte doğrulanır)

        var sms = await Farmer();
        await F.WithDb((db, _) => db.Households.Where(h => h.Id == sms.HouseholdId).ExecuteUpdateAsync(s => s.SetProperty(h => h.NotificationChannel, NotificationChannel.Sms)));
        F.Sms.Clear();
        var sid = await Requested(sms, 700m);
        await Ok(await Act(Muh, sid, "reject", new { reason = "olmadı" }));
        Assert.Empty(await F.WithDb((db, _) => db.Notifications.Where(x => x.UserId == sms.UserId && x.Type == "advance.rejected").ToListAsync())); // SMS tercihli: uygulama içi yok
        await F.RunJobs();
        var message = Assert.Single(F.Sms.Messages, m => m.PhoneE164.EndsWith(sms.Phone[^10..]));
        Assert.DoesNotContain("olmadı", message.Text); // gerekçe SMS'e yazılmaz

        // kota dolu: günde 5 -> sonraki bildirim uygulama içine düşer
        for (var i = 0; i < 6; i++)
        {
            var r = await Requested(sms, 10m);
            await Ok(await Act(Muh, r, "approve"));
            await Ok(await Act(sms, r, "cancel"));
        }
        await F.RunJobs();
        Assert.Equal(5, F.Sms.Messages.Count(m => m.PhoneE164.EndsWith(sms.Phone[^10..])));
        Assert.True(await F.WithDb((db, _) => db.Notifications.AnyAsync(x => x.UserId == sms.UserId && x.Type == "advance.approved")));
    }
}

public sealed class CashTests : Faz6TestBase
{
    [DbFact]
    public async Task Open_record_close_computes_expected_and_difference_and_closed_day_is_immutable()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Muh).PostAsJsonAsync("/api/cash/days/open", new { openingAmount = 1m })).StatusCode); // muhasebe yalnızca görür
        var day = await OpenDay(1000m);
        var dayId = day.GetProperty("day").GetProperty("id").GetGuid();
        Assert.Equal("cash_day_already_open", await ErrorCode(await As(Cash).PostAsJsonAsync("/api/cash/days/open", new { openingAmount = 5m })));

        var cid = Guid.NewGuid();
        object Mv(Guid c, string type, decimal amt, string d) => new { clientId = c, type, amount = amt, description = d };
        var m1 = await Ok(await As(Cash).PostAsJsonAsync("/api/cash/movements", Mv(cid, "ManualIn", 200m, "Bozuk para")));
        Assert.Equal(1200m, m1.GetProperty("expectedAmount").GetDecimal());
        var dup = await Ok(await As(Cash).PostAsJsonAsync("/api/cash/movements", Mv(cid, "ManualIn", 200m, "Bozuk para")));
        Assert.True(dup.GetProperty("alreadyExisted").GetBoolean());
        Assert.Equal("client_id_conflict", await ErrorCode(await As(Cash).PostAsJsonAsync("/api/cash/movements", Mv(cid, "ManualIn", 5m, "başka"))));
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Cash).PostAsJsonAsync("/api/cash/movements", Mv(Guid.NewGuid(), "ManualOut", 5m, ""))).StatusCode); // açıklama zorunlu
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Cash).PostAsJsonAsync("/api/cash/movements", Mv(Guid.NewGuid(), "AdvancePayout", 5m, "x"))).StatusCode);
        await Ok(await As(Cash).PostAsJsonAsync("/api/cash/movements", Mv(Guid.NewGuid(), "ManualOut", 50m, "Kırtasiye")));

        var farmer = await Farmer();
        var adv = await ApprovedAdvance(farmer, 300m);
        await Ok(await Act(Cash, adv, "pay"));

        var closed = await Ok(await As(Cash).PostAsJsonAsync($"/api/cash/days/{dayId}/close", new { countedAmount = 840m, note = "10 TL eksik" }));
        var d = closed.GetProperty("day");
        Assert.Equal(850m, d.GetProperty("expectedAmount").GetDecimal()); // 1000 + 200 - 50 - 300
        Assert.Equal(840m, d.GetProperty("countedAmount").GetDecimal());
        Assert.Equal(-10m, d.GetProperty("difference").GetDecimal());
        Assert.Equal("cash_day_not_open", await ErrorCode(await As(Cash).PostAsJsonAsync($"/api/cash/days/{dayId}/close", new { countedAmount = 1m })));
        Assert.Equal("cash_day_not_open", await ErrorCode(await As(Cash).PostAsJsonAsync("/api/cash/movements", Mv(Guid.NewGuid(), "ManualIn", 5m, "kapalı"))));

        // veritabanı seviyesinde de değişmez
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("UPDATE cash_movements SET amount = 1")));
        Assert.Equal("MKP15", Pg(ex)?.SqlState);
        var ex2 = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("UPDATE cash_days SET counted_amount = 1")));
        Assert.Equal("MKP16", Pg(ex2)?.SqlState);

        var current = await Ok(await As(Muh).GetAsync("/api/cash/current"));
        Assert.Equal(JsonValueKind.Null, current.GetProperty("open").ValueKind);
        Assert.Equal(840m, current.GetProperty("suggestedOpeningAmount").GetDecimal());
        var report = await Ok(await As(Muh).GetAsync($"/api/cash/days/{dayId}"));
        Assert.Equal(3, report.GetProperty("movements").GetArrayLength());
        await OpenDay(840m); // kapandıktan sonra yeni gün açılabilir
    }

    [DbFact]
    public async Task Cash_authorization_and_validation()
    {
        var farmer = await Farmer();
        var before = await Audits(farmer.UserId);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(farmer).GetAsync("/api/cash/current")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(farmer).PostAsJsonAsync("/api/cash/days/open", new { openingAmount = 1m })).StatusCode);
        Assert.Equal(before, await Audits(farmer.UserId));
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Cash).PostAsJsonAsync("/api/cash/days/open", new { openingAmount = -1m })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Muh).PostAsJsonAsync("/api/cash/movements", new { clientId = Guid.NewGuid(), type = "ManualIn", amount = 1m, description = "x" })).StatusCode);
    }
}

/// <summary>Faz 6 düzeltme turu: onaylayanın iptali, ödemeyi geri alma, gün sonu süre sınırı, SMS düşüşü, idempotency, kasa kuralları, yarışlar.</summary>
public sealed class Faz6ReviewTests : Faz6TestBase
{
    private Task<HttpResponseMessage> Pay(ApiFactory.TestUser who, Guid id, Guid? rid = null) =>
        As(who).PostAsJsonAsync($"/api/advance/requests/{id}/pay", new { clientRequestId = rid });

    [DbFact]
    public async Task Approver_cancels_an_unpaid_approved_advance_with_a_reason_notifies_and_flags_self_approval()
    {
        var farmer = await Farmer();
        var id = await ApprovedAdvance(farmer, 200m);
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(Muh, id, "cancel", new { reason = "" })).StatusCode); // gerekçe zorunlu
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Cashier, id, "cancel", new { reason = "kasiyer iptal edemez" })).StatusCode);
        var cancelled = await Ok(await Act(Muh, id, "cancel", new { reason = "Hane borcu yüksek" }));
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());
        Assert.True(await F.WithDb((db, _) => db.Notifications.AnyAsync(n => n.UserId == farmer.UserId && n.Type == "advance.cancelled")));
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(a => a.ActorUserId == Muh.UserId && a.Operation == "CancelAdvanceCommand" && a.Note == "Hane borcu yüksek")));

        // beklemedeki talebi onaylayan iptal edemez (reddeder); ödenen iptal edilemez; kendi hanesindeki avansı iptal eden işaretlenir
        var requested = await Requested(await Farmer());
        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Muh, requested, "cancel", new { reason = "beklemede" })).StatusCode);
        var self = await F.CreateUser(["accounting"], withHousehold: true);
        var mine = (await Ok(await RequestAdv(Cashier, self.HouseholdId, 50m))).GetProperty("request").GetProperty("id").GetGuid();
        await Ok(await Act(Muh, mine, "approve"));
        await Ok(await Act(self, mine, "cancel", new { reason = "kendi hanem" }));
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(a => a.ActorUserId == self.UserId && a.Operation == "CancelAdvanceCommand" && a.IsSelfApproval)));
        var paid = await ApprovedAdvance(await Farmer(), 10m);
        await OpenDay();
        await Ok(await Pay(Cashier, paid));
        Assert.Equal("advance_invalid_state", await ErrorCode(await Act(Muh, paid, "cancel", new { reason = "ödenmiş" })));
    }

    [DbFact]
    public async Task Reversing_a_payment_writes_a_reversal_entry_a_cash_inflow_and_locks_against_double_reversal()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        await Milk(hh, 100m, 20m); // +2000
        var id = await ApprovedAdvance(farmer, 500m);
        var dayId = (await OpenDay(1000m)).GetProperty("day").GetProperty("id").GetGuid();
        await Ok(await Pay(Cashier, id));
        Assert.Equal(1500m, await Balance(hh));

        Assert.Equal(HttpStatusCode.Forbidden, (await Act(Cashier, id, "reverse-payment", new { reason = "yanlış" })).StatusCode); // kasiyer geri alamaz
        Assert.Equal(HttpStatusCode.BadRequest, (await Act(Muh, id, "reverse-payment", new { reason = "" })).StatusCode);
        // genel ters kayıt avans kayıtlarına uygulanmaz
        var entryId = (await Adv(id)).LedgerEntryId!.Value;
        Assert.Equal(HttpStatusCode.Conflict, (await As(Muh).PostAsJsonAsync("/api/ledger/entries/" + entryId + "/reverse", new { reason = "genel" })).StatusCode);

        var done = await Ok(await Act(Muh, id, "reverse-payment", new { reason = "Para teslim edilmedi" }));
        Assert.Equal("Reversed", done.GetProperty("advance").GetProperty("status").GetString());
        Assert.Equal(1000m, done.GetProperty("expectedCashAfter").GetDecimal()); // 1000 - 500 + 500
        Assert.Equal(2000m, await Balance(hh));
        var reversal = await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().SingleAsync(e => e.ReversesEntryId == entryId));
        Assert.Equal((LedgerDirection.Credit, 500m), (reversal.Direction, reversal.Amount));
        var movements = await F.WithDb((db, _) => db.CashMovements.AsNoTracking().Where(m => m.AdvanceRequestId == id).OrderBy(m => m.CreatedAt).ToListAsync());
        Assert.Equal([CashMovementType.AdvancePayout, CashMovementType.AdvanceReversal], movements.Select(m => m.Type).ToArray());
        Assert.Equal(CashDirection.In, movements[1].Direction);
        Assert.Equal("advance_invalid_state", await ErrorCode(await Act(Muh, id, "reverse-payment", new { reason = "tekrar" })));
        Assert.Equal(1, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.ReversesEntryId == entryId)));

        // dönemde ödenen net avans: geri alınan düşülür
        var ctx = (await Ok(await As(Muh).GetAsync($"/api/advance/requests/{id}"))).GetProperty("context");
        Assert.Equal(0m, ctx.GetProperty("advancesPaidInPeriod").GetDecimal());
        var close = await Ok(await As(Cashier).PostAsJsonAsync($"/api/cash/days/{dayId}/close", new { countedAmount = 1000m }));
        Assert.Equal(0m, close.GetProperty("day").GetProperty("difference").GetDecimal());
    }

    [DbFact]
    public async Task Reversal_needs_an_open_cash_day_and_a_new_advance_can_follow()
    {
        var farmer = await Farmer();
        var id = await ApprovedAdvance(farmer, 100m);
        var dayId = (await OpenDay()).GetProperty("day").GetProperty("id").GetGuid();
        await Ok(await Pay(Cashier, id));
        await Ok(await As(Cashier).PostAsJsonAsync($"/api/cash/days/{dayId}/close", new { countedAmount = 4900m }));
        Assert.Equal("cash_day_not_open", await ErrorCode(await Act(Muh, id, "reverse-payment", new { reason = "gün kapalı" })));
        Assert.Equal(AdvanceStatus.Paid, (await Adv(id)).Status);
        Assert.Equal(0, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.ReversesEntryId == (db.AdvanceRequests.Where(a => a.Id == id).Select(a => a.LedgerEntryId).First()))));
    }

    [DbFact]
    public async Task Shop_reversal_through_the_generic_ledger_path_follows_the_same_period_rule_as_cancel()
    {
        var hh = (await Farmer()).HouseholdId!.Value;
        var viaCancel = (await Ok(await Sale(Cashier, hh, 10m, "P-1"))).GetProperty("sale");
        var viaLedger = (await Ok(await Sale(Cashier, hh, 20m, "P-2"))).GetProperty("sale");
        var period = (await Periods()).Single();
        AdvancePast(period); // dönem bitti ama kapanmadı (Open): ters kayıt orijinalin dönemine gider
        await Ok(await As(Muh).PostAsJsonAsync($"/api/shop/credit-sales/{viaCancel.GetProperty("id").GetGuid()}/cancel", new { reason = "iptal yolu" }));
        await Ok(await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{viaLedger.GetProperty("ledgerEntryId").GetGuid()}/reverse", new { reason = "genel yol" }));
        foreach (var sale in new[] { viaCancel, viaLedger })
        {
            var entryId = sale.GetProperty("ledgerEntryId").GetGuid();
            var (orig, rev) = await F.WithDb(async (db, _) => (await db.LedgerEntries.AsNoTracking().SingleAsync(e => e.Id == entryId), await db.LedgerEntries.AsNoTracking().SingleAsync(e => e.ReversesEntryId == entryId)));
            Assert.Equal(orig.PeriodId, rev.PeriodId);
        }
        Assert.Equal(2, await F.WithDb((db, _) => db.CreditSales.CountAsync(s => s.HouseholdId == hh && s.CancelledAt != null)));
    }

    [DbFact]
    public async Task Expiry_is_the_end_of_the_nth_turkey_day_payable_at_2359_and_expired_at_midnight()
    {
        var farmer = await Farmer();
        var id = await ApprovedAdvance(farmer, 100m);
        var expires = (await Adv(id)).ExpiresAt!.Value;
        Assert.Equal(TurkeyTime.StartOfDay(TurkeyTime.ToLocalDate((await Adv(id)).DecidedAt!.Value).AddDays(8)), expires);
        F.Clock.Advance(expires.AddMinutes(-2) - F.Clock.GetUtcNow()); // son günün 23:58'i
        await OpenDay();
        var paid = await Ok(await Pay(Cashier, id));
        Assert.Equal("Paid", paid.GetProperty("advance").GetProperty("status").GetString());

        var lateId = await ApprovedAdvance(await Farmer(), 100m);
        var lateExpires = (await Adv(lateId)).ExpiresAt!.Value;
        F.Clock.Advance(lateExpires.AddMinutes(1) - F.Clock.GetUtcNow()); // gece yarısını geçti (yeni Türkiye günü)
        await Ok(await As(Cashier).PostAsJsonAsync($"/api/cash/days/{(await F.WithDb((db, _) => db.CashDays.Where(d => d.Status == CashDayStatus.Open).Select(d => d.Id).SingleAsync()))}/close", new { countedAmount = 4900m }));
        await OpenDay();
        Assert.Equal("advance_expired", await ErrorCode(await Pay(Cashier, lateId)));
    }

    private async Task<DateTimeOffset> ApprovedAdvanceAt(ApiFactory.TestUser farmer, decimal amount)
    {
        var id = await ApprovedAdvance(farmer, amount);
        return (await Adv(id)).ExpiresAt!.Value;
    }

    [DbFact]
    public async Task Sms_notice_falls_back_to_in_app_when_the_quota_fills_before_sending_and_when_sending_fails_permanently()
    {
        // (a) gönderim anında kota dolu
        var a = await Farmer();
        await F.WithDb((db, _) => db.Households.Where(h => h.Id == a.HouseholdId).ExecuteUpdateAsync(s => s.SetProperty(h => h.NotificationChannel, NotificationChannel.Sms)));
        F.Sms.Clear();
        var id = await Requested(a, 100m);
        await Ok(await Act(Muh, id, "approve"));
        await F.WithDb(async (db, p) =>
        {
            var personId = a.PersonId;
            for (var i = 0; i < 5; i++)
                db.SmsLog.Add(new MultiKoop.Api.Modules.Auth.Domain.SmsLogEntry { Id = Guid.NewGuid(), PersonId = personId, PhoneHash = "x", Kind = MultiKoop.Api.Modules.Auth.Domain.SmsKind.Notice, SentAt = F.Clock.GetUtcNow() });
            await db.SaveChangesAsync();
        });
        await F.RunJobs();
        Assert.DoesNotContain(F.Sms.Messages, m => m.PhoneE164.EndsWith(a.Phone[^10..]));
        Assert.True(await F.WithDb((db, _) => db.Notifications.AnyAsync(n => n.UserId == a.UserId && n.Type == "advance.approved")));

        // (b) kalıcı gönderim hatası (MaxAttempts dolunca)
        var b = await Farmer();
        await F.WithDb((db, _) => db.Households.Where(h => h.Id == b.HouseholdId).ExecuteUpdateAsync(s => s.SetProperty(h => h.NotificationChannel, NotificationChannel.Sms)));
        var bid = await Requested(b, 100m);
        F.Sms.Throw = true;
        await Ok(await Act(Muh, bid, "reject", new { reason = "olmadı" }));
        for (var i = 0; i < 12; i++) { await F.RunJobs(); F.Clock.Advance(TimeSpan.FromHours(2)); }
        F.Sms.Throw = false;
        Assert.True(await F.WithDb((db, _) => db.SmsOutbox.AnyAsync(x => x.PersonId == b.PersonId && x.FailedAt != null)));
        var n = Assert.Single(await F.WithDb((db, _) => db.Notifications.AsNoTracking().Where(x => x.UserId == b.UserId && x.Type == "advance.rejected").ToListAsync()));
        Assert.Contains("olmadı", n.Body);
        Assert.DoesNotContain(F.Sms.Messages, m => m.PhoneE164.EndsWith(b.Phone[^10..]));
    }

    [DbFact]
    public async Task Approval_context_includes_the_summary_of_unclosed_previous_periods()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        await Milk(hh, 100m, 20m); // +2000 (ilk dönem)
        var p1 = (await Periods()).Single();
        AdvancePast(p1); // ilk dönem bitti ama kapanmadı
        await Milk(hh, 10m, 20m); // yeni dönemi oluşturur (+200)
        var id = await Requested(farmer, 100m);
        var ctx = (await Ok(await As(Muh).GetAsync($"/api/advance/requests/{id}"))).GetProperty("context");
        Assert.Equal(200m, ctx.GetProperty("balance").GetProperty("milkEarnings").GetDecimal());
        var prev = Assert.Single(ctx.GetProperty("previousOpenPeriods").EnumerateArray());
        Assert.Equal(p1.Id, prev.GetProperty("period").GetProperty("id").GetGuid());
        Assert.Equal(2000m, prev.GetProperty("balance").GetProperty("milkEarnings").GetDecimal());
    }

    [DbFact]
    public async Task Sms_texts_sent_to_the_phone_carry_no_amount()
    {
        var f = await Farmer();
        await F.WithDb((db, _) => db.Households.Where(h => h.Id == f.HouseholdId).ExecuteUpdateAsync(s => s.SetProperty(h => h.NotificationChannel, NotificationChannel.Sms)));
        F.Sms.Clear();
        var id = await Requested(f, 1234.56m);
        await Ok(await Act(Muh, id, "approve"));
        await F.RunJobs();
        var sms = Assert.Single(F.Sms.Messages, m => m.PhoneE164.EndsWith(f.Phone[^10..]));
        Assert.DoesNotContain("1.234", sms.Text);
        Assert.DoesNotContain("TL", sms.Text);
    }

    [DbFact]
    public async Task Pay_retry_with_the_same_client_request_id_returns_the_existing_result_otherwise_conflict()
    {
        var farmer = await Farmer();
        var id = await ApprovedAdvance(farmer, 120m);
        await OpenDay();
        var rid = Guid.NewGuid();
        var first = await Ok(await Pay(Cashier, id, rid));
        Assert.False(first.GetProperty("alreadyExisted").GetBoolean());
        var again = await Ok(await Pay(Cashier, id, rid));
        Assert.True(again.GetProperty("alreadyExisted").GetBoolean());
        Assert.Equal(first.GetProperty("cashMovementId").GetGuid(), again.GetProperty("cashMovementId").GetGuid());
        Assert.Equal("advance_invalid_state", await ErrorCode(await Pay(Cashier, id, Guid.NewGuid())));
        Assert.Equal("advance_invalid_state", await ErrorCode(await Pay(Cashier, id)));
        var other = await F.CreateUser(["cashier"]);
        Assert.Equal("advance_invalid_state", await ErrorCode(await Pay(other, id, rid)));
        Assert.Equal(1, await F.WithDb((db, _) => db.CashMovements.CountAsync(m => m.AdvanceRequestId == id)));
    }

    [DbFact]
    public async Task Concurrent_requests_with_the_same_client_id_all_succeed_and_create_one_request()
    {
        var farmer = await Farmer();
        var cid = Guid.NewGuid();
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => RequestAdv(farmer, null, 300m, cid)));
        Assert.All(results, r => Assert.True(r.IsSuccessStatusCode, r.StatusCode.ToString()));
        Assert.Equal(1, await F.WithDb((db, _) => db.AdvanceRequests.CountAsync(a => a.ClientId == cid)));
        Assert.Equal(5, (await Task.WhenAll(results.Select(async r => (await Body(r)).GetProperty("alreadyExisted").GetBoolean()))).Count(x => x));
    }

    [DbFact]
    public async Task Cash_opening_difference_manual_out_limit_and_stale_day_rules()
    {
        var first = (await OpenDay(1000m)).GetProperty("day");
        Assert.Equal(JsonValueKind.Null, first.GetProperty("openingDifference").ValueKind);
        var d1 = first.GetProperty("id").GetGuid();
        // elle çıkış beklenen nakitten büyükse reddedilir
        object Out(decimal a) => new { clientId = Guid.NewGuid(), type = "ManualOut", amount = a, description = "çıkış" };
        Assert.Equal("cash_insufficient", await ErrorCode(await As(Cash).PostAsJsonAsync("/api/cash/movements", Out(1000.01m))));
        await Ok(await As(Cash).PostAsJsonAsync("/api/cash/movements", Out(1000m)));
        await Ok(await As(Cash).PostAsJsonAsync($"/api/cash/days/{d1}/close", new { countedAmount = 980m }));

        // sonraki açılışta önceki sayımdan fark kaydedilir (engel yok)
        var second = (await OpenDay(1005m)).GetProperty("day");
        Assert.Equal(980m, second.GetProperty("previousClosingAmount").GetDecimal());
        Assert.Equal(25m, second.GetProperty("openingDifference").GetDecimal());

        // gün bugüne ait değilse hareket ve avans ödemesi reddedilir; kapatmak mümkündür
        var id = await ApprovedAdvance(await Farmer(), 50m);
        F.Clock.Advance(TimeSpan.FromHours(30));
        Assert.Equal("cash_day_stale", await ErrorCode(await As(Cash).PostAsJsonAsync("/api/cash/movements", new { clientId = Guid.NewGuid(), type = "ManualIn", amount = 5m, description = "eski gün" })));
        Assert.Equal("cash_day_stale", await ErrorCode(await Pay(Cashier, id)));
        await Ok(await As(Cash).PostAsJsonAsync($"/api/cash/days/{second.GetProperty("id").GetGuid()}/close", new { countedAmount = 1005m }));
        await OpenDay(1005m);
    }

    [DbFact]
    public async Task Pay_and_expiry_race_leaves_exactly_one_consistent_outcome()
    {
        var farmer = await Farmer();
        var id = await ApprovedAdvance(farmer, 90m);
        F.Clock.Advance((await Adv(id)).ExpiresAt!.Value - F.Clock.GetUtcNow() + TimeSpan.FromMinutes(1));
        await OpenDay();
        var pay = Pay(Cashier, id);
        var job = Task.Run(async () =>
        {
            using var scope = F.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IAdvanceExpiryProcessor>().ProcessDue(default);
        });
        await Task.WhenAll(pay, job);
        Assert.False((await pay).IsSuccessStatusCode); // süre dolmuş: ödeme asla başarılı olmaz
        var a = await Adv(id);
        Assert.Equal(AdvanceStatus.Expired, a.Status);
        Assert.Equal(0, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.SourceModule == LedgerSources.Advance && e.SourceRecordId == id)));
        Assert.Equal(0, await F.WithDb((db, _) => db.CashMovements.CountAsync(m => m.AdvanceRequestId == id)));
    }

    [DbFact]
    public async Task Cash_close_and_payment_race_never_leaves_a_payment_outside_the_counted_day()
    {
        var farmer = await Farmer();
        var id = await ApprovedAdvance(farmer, 200m);
        var dayId = (await OpenDay(1000m)).GetProperty("day").GetProperty("id").GetGuid();
        var pay = Pay(Cashier, id);
        var close = As(Cashier).PostAsJsonAsync($"/api/cash/days/{dayId}/close", new { countedAmount = 800m });
        await Task.WhenAll(pay, close);
        Assert.True((await close).IsSuccessStatusCode);
        var day = await F.WithDb((db, _) => db.CashDays.AsNoTracking().SingleAsync(d => d.Id == dayId));
        var movements = await F.WithDb((db, _) => db.CashMovements.AsNoTracking().Where(m => m.CashDayId == dayId).ToListAsync());
        if ((await pay).IsSuccessStatusCode)
        {
            // ödeme önce girdi: kapanışın beklenen tutarına dahildir
            Assert.Single(movements);
            Assert.Equal(800m, day.ExpectedAmount);
            Assert.Equal(AdvanceStatus.Paid, (await Adv(id)).Status);
        }
        else
        {
            // kapanış önce girdi: ödeme reddedildi ve hiçbir şey yazılmadı
            Assert.Equal("cash_day_not_open", await ErrorCode(await pay));
            Assert.Empty(movements);
            Assert.Equal(1000m, day.ExpectedAmount);
            Assert.Equal(AdvanceStatus.Approved, (await Adv(id)).Status);
            Assert.Equal(0, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.SourceRecordId == id)));
        }
    }

    [DbFact]
    public async Task Advance_payment_is_rejected_when_the_expected_cash_is_insufficient_and_passes_when_equal()
    {
        var farmer = await Farmer();
        var id = await ApprovedAdvance(farmer, 150m);
        await OpenDay(100m);
        Assert.Equal("cash_insufficient", await ErrorCode(await Pay(Cashier, id)));
        Assert.Equal(AdvanceStatus.Approved, (await Adv(id)).Status);
        Assert.Equal(0, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.SourceModule == LedgerSources.Advance && e.SourceRecordId == id)));
        Assert.Equal(0, await F.WithDb((db, _) => db.CashMovements.CountAsync(m => m.AdvanceRequestId == id)));
        await Ok(await As(Cash).PostAsJsonAsync("/api/cash/movements", new { clientId = Guid.NewGuid(), type = "ManualIn", amount = 50m, description = "kasaya giriş" }));
        var paid = await Ok(await Pay(Cashier, id)); // beklenen 150 = avans tutarı: geçer
        Assert.Equal(0m, paid.GetProperty("expectedCashAfter").GetDecimal());
    }

    [DbFact]
    public async Task Accounting_enters_old_credit_sales_in_an_open_period_while_the_cashier_stays_within_two_days()
    {
        var hh = (await Farmer()).HouseholdId!.Value;
        await Ok(await Sale(Cashier, hh, 5m, "OLD-0"));
        var period = (await Periods()).Single();
        var diff = Today.DayNumber - period.StartDate.DayNumber;
        if (diff < 4) F.Clock.Advance(TimeSpan.FromDays(4 - diff)); // bugün dönem içinde kalır, dönem başlangıcı en az 4 gün geride
        var old = Today.AddDays(-4);
        Assert.True(old >= period.StartDate);

        Assert.Equal("shop_backdate_limit", await ErrorCode(await Sale(Cashier, hh, 10m, "OLD-1", old)));
        var res = await Ok(await Sale(Muh, hh, 10m, "OLD-2", old));
        var sale = res.GetProperty("sale");
        Assert.Equal(old, DateOnly.Parse(sale.GetProperty("saleDate").GetString()!));
        Assert.Equal(HttpStatusCode.BadRequest, (await Sale(Muh, hh, 10m, null, Today.AddDays(1))).StatusCode); // gelecek tarih hiçbir zaman

        // kasiyer muhasebenin girdiği satışı iptal edemez; muhasebe eder
        var id = sale.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Cashier).PostAsJsonAsync($"/api/shop/credit-sales/{id}/cancel", new { reason = "kasiyer" })).StatusCode);
        Assert.True((await Ok(await As(Muh).PostAsJsonAsync($"/api/shop/credit-sales/{id}/cancel", new { reason = "muhasebe iptali" }))).GetProperty("isCancelled").GetBoolean());

        // kapalı döneme muhasebe de giremez
        AdvancePast(period);
        await Prepare(period.Id);
        await Ok(await Approve(period.Id, 1));
        Assert.Equal("period_closed", await ErrorCode(await Sale(Muh, hh, 10m, "OLD-3", period.StartDate)));
    }

    [DbFact]
    public async Task Statement_entries_tell_whether_they_can_be_reversed_and_reversal_rows_come_from_the_ledger_source()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var sale = (await Ok(await Sale(Cashier, hh, 25m, "R-9"))).GetProperty("sale");
        var advId = await ApprovedAdvance(farmer, 100m);
        await Milk(hh, 10m, 20m);
        await OpenDay();
        await Ok(await Pay(Cashier, advId));
        await Ok(await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{sale.GetProperty("ledgerEntryId").GetGuid()}/reverse", new { reason = "genel" }));

        var statement = await Ok(await As(Muh).GetAsync($"/api/ledger/households/{hh}/statement?pageSize=100"));
        var entries = statement.GetProperty("entries").GetProperty("items").EnumerateArray().ToList();
        bool Can(Func<JsonElement, bool> pick) => entries.Single(pick).GetProperty("canReverse").GetBoolean();
        Assert.False(Can(e => e.GetProperty("sourceModule").GetString() == "Advance")); // avans ödemesi: "ödemeyi geri al" ile
        Assert.False(Can(e => e.GetProperty("sourceModule").GetString() == "Shop")); // zaten ters çevrilmiş
        Assert.False(Can(e => e.GetProperty("sourceModule").GetString() == "Ledger")); // ters kayıt satırı (kaynak: Ledger)
        Assert.True(Can(e => e.GetProperty("sourceModule").GetString() == "Milk")); // süt kaydı yok (yalnızca defter satırı): genel yolla geri alınabilir

        var own = await Ok(await As(farmer).GetAsync($"/api/ledger/households/{hh}/statement?pageSize=100"));
        Assert.All(own.GetProperty("entries").GetProperty("items").EnumerateArray(), e => Assert.False(e.GetProperty("canReverse").GetBoolean())); // izni yok
    }

    [DbFact]
    public async Task Open_exists_error_carries_the_existing_advance_id_and_requester_cancel_needs_no_reason()
    {
        var farmer = await Farmer();
        var first = await Requested(farmer, 100m);
        var body = await Body(await RequestAdv(farmer, null, 50m));
        Assert.Equal("advance_open_exists", body.GetProperty("code").GetString());
        Assert.Equal(first, body.GetProperty("existingAdvanceId").GetGuid());
        Assert.Equal("Cancelled", (await Ok(await Act(farmer, first, "cancel"))).GetProperty("status").GetString()); // talep eden/hane: gerekçe zorunlu değil
    }
}
