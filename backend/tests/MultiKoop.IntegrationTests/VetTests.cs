using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 4: veteriner modülü (görünürlük, ledger yalıtımı, ödeme, düzeltme/iptal, hatırlatma, gizlilik).</summary>
public sealed class VetTests : VetTestBase
{
    [DbFact]
    public async Task Record_totals_use_line_rounding_and_snapshot_survives_price_change_and_ledger_is_untouched()
    {
        var farmer = await Farmer();
        var visit = await Visit(Vet, 100m); var drug = await Drug(Vet, 33.33m);
        var ledgerBefore = await LedgerCount();
        var periodsBefore = (await Periods()).Count;
        var a = await Animal(Vet, farmer.HouseholdId);
        var rec = await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m), Line(drug, 2.5m)], [a.Id]);
        Assert.Equal(100m, Dec(rec.GetProperty("summary"), "serviceTotal"));
        Assert.Equal(83.33m, Dec(rec.GetProperty("summary"), "medicineTotal"));
        Assert.Equal(183.33m, Dec(rec.GetProperty("summary"), "total"));

        // fiyat değişir: eski işlem eski fiyatını korur
        Assert.Equal(HttpStatusCode.OK, (await As(Vet).PostAsJsonAsync($"/api/vet/price-items/{drug}/price", new { price = 60m })).StatusCode);
        var again = await GetRecord(Vet, IdOf(rec));
        Assert.Equal(183.33m, Dec(again.GetProperty("summary"), "total"));
        var line = again.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("kind").GetString() == "Medicine");
        Assert.Equal(33.33m, line.GetProperty("unitPrice").GetDecimal());

        await Pay(Vet, farmer.HouseholdId, null, 50m);
        Assert.Equal(ledgerBefore, await LedgerCount());
        Assert.Equal(periodsBefore, (await Periods()).Count);
        Assert.Equal(0m, await Balance(farmer.HouseholdId!.Value));
    }

    [DbFact]
    public async Task Visibility_between_vets_and_forbidden_roles_and_idor()
    {
        var farmer = await Farmer();
        var visit = await Visit(Vet);
        var a = await Animal(Vet, farmer.HouseholdId);
        var rec = await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m)], [a.Id], internalNote: "gizli");
        var id = IdOf(rec);

        // başka veteriner: işlem 404, listede yok, fiyat kalemi yok; hayvan ortak
        Assert.Equal(HttpStatusCode.NotFound, (await As(Vet2).GetAsync($"/api/vet/records/{id}")).StatusCode);
        var list = await Ok(await As(Vet2).GetAsync("/api/vet/records"));
        Assert.Equal(0, list.GetProperty("records").GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, (await As(Vet2).GetAsync($"/api/vet/animals/{a.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(Vet2).PostAsJsonAsync($"/api/vet/records/{id}/cancel", new { reason = "yetkisiz deneme" })).StatusCode);
        var otherItems = await Ok(await As(Vet2).GetAsync("/api/vet/price-items"));
        Assert.DoesNotContain(otherItems.EnumerateArray(), i => i.GetProperty("id").GetGuid() == visit);
        // başkasının kalemi ile işlem girilemez
        var foreign = await PostRecord(Vet2, farmer.HouseholdId, null, [Line(visit, 1m)]);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        // YK, muhasebe, kasiyer, sistem sahibi: yasak
        foreach (var who in new[] { Board, Muh, Cashier, Ss })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).GetAsync($"/api/vet/records/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).GetAsync("/api/vet/records")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).GetAsync("/api/vet/balances")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).GetAsync("/api/vet/payments")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).GetAsync("/api/vet/customers")).StatusCode);
        }
    }

    [DbFact]
    public async Task Farmer_sees_own_household_from_all_vets_without_internal_note_and_not_others()
    {
        var farmer = await Farmer(); var other = await Farmer();
        var visit = await Visit(Vet); var visit2 = await Visit(Vet2, 70m);
        var a = await Animal(Vet, farmer.HouseholdId);
        var b = await Animal(Vet, other.HouseholdId);
        var r1 = await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m)], [a.Id], internalNote: "çok gizli", nextCheck: Today.AddDays(5), nextKind: "NextDose");
        await Rec(Vet2, farmer.HouseholdId, null, [Line(visit2, 1m)], [a.Id]);
        var rOther = await Rec(Vet, other.HouseholdId, null, [Line(visit, 1m)], [b.Id]);
        var cancelled = await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m)], [a.Id]);
        await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/records/{IdOf(cancelled)}/cancel", new { reason = "hatalı" }));

        var mine = await Ok(await As(farmer).GetAsync("/api/vet/my/records"));
        var items = mine.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        Assert.DoesNotContain("çok gizli", mine.GetRawText());
        Assert.DoesNotContain("internalNote", mine.GetRawText());
        Assert.DoesNotContain("method", mine.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(items, i => i.GetProperty("id").GetGuid() == IdOf(rOther));
        Assert.Equal(HttpStatusCode.NotFound, (await As(farmer).GetAsync($"/api/vet/my/records/{IdOf(rOther)}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(farmer).GetAsync($"/api/vet/my/animals/{b.Id}")).StatusCode);
        var animal = await Ok(await As(farmer).GetAsync($"/api/vet/my/animals/{a.Id}"));
        Assert.Equal(2, animal.GetProperty("records").GetArrayLength());
        var animals = await Ok(await As(farmer).GetAsync("/api/vet/my/animals"));
        Assert.Single(animals.GetProperty("items").EnumerateArray());
        var checks = await Ok(await As(farmer).GetAsync("/api/vet/my/upcoming-checks"));
        Assert.Single(checks.EnumerateArray());
        // çiftçi veteriner uçlarına giremez
        Assert.Equal(HttpStatusCode.Forbidden, (await As(farmer).GetAsync("/api/vet/records")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostRecord(farmer, farmer.HouseholdId, null, [Line(visit, 1m)])).StatusCode);
    }

    [DbFact]
    public async Task Non_member_customer_is_private_to_the_creating_vet_and_phone_is_masked_in_lists()
    {
        var visit = await Visit(Vet);
        var phone = "+90" + ApiFactory.NewPhone();
        var created = await Ok(await As(Vet).PostAsJsonAsync("/api/vet/customers", new { name = "Ali", phone, village = "X" }));
        var cid = created.GetProperty("id").GetGuid();
        var list = await Ok(await As(Vet).GetAsync("/api/vet/customers"));
        var row = list.GetProperty("items").EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == cid);
        Assert.DoesNotContain(phone[^7..], row.GetProperty("phone").GetString());
        var detail = await Ok(await As(Vet).GetAsync($"/api/vet/customers/{cid}"));
        Assert.Equal(phone, detail.GetProperty("phone").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await As(Vet2).GetAsync($"/api/vet/customers/{cid}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostRecord(Vet2, null, cid, [Line(await Visit(Vet2), 1m)])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(Vet2).PostAsJsonAsync("/api/vet/animals", new { earTag = NewTag(), species = "Cattle", sex = "Male", ownerCustomerId = cid })).StatusCode);
        // müşteri işlemi girilir; kontrol listesinde görünür, bildirim üretilmez
        var rec = await Rec(Vet, null, cid, [Line(visit, 1m)], nextCheck: Today.AddDays(3), nextKind: "Checkup");
        Assert.Null(await ReminderOf(IdOf(rec)));
        var up = await Ok(await As(Vet).GetAsync("/api/vet/upcoming-checks"));
        Assert.Contains(up.EnumerateArray(), u => u.GetProperty("recordId").GetGuid() == IdOf(rec));
        // aynı telefon aynı veterinerde tekil, diğer veterinerde serbest
        Assert.Equal(HttpStatusCode.Conflict, (await As(Vet).PostAsJsonAsync("/api/vet/customers", new { name = "Veli", phone })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await As(Vet2).PostAsJsonAsync("/api/vet/customers", new { name = "Veli", phone })).StatusCode);
    }

    [DbFact]
    public async Task Animals_ear_tag_is_unique_and_normalized_and_owner_history_is_kept()
    {
        var f1 = await Farmer(); var f2 = await Farmer();
        var tag = NewTag();
        var a = await Animal(Vet, f1.HouseholdId, tag: tag.ToLowerInvariant().Insert(2, " "));
        Assert.Equal(tag, a.Tag);
        Assert.Equal(HttpStatusCode.Conflict, (await As(Vet2).PostAsJsonAsync("/api/vet/animals", new { earTag = tag, species = "Sheep", sex = "Male", ownerHouseholdId = f2.HouseholdId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Vet).PostAsJsonAsync("/api/vet/animals", new { earTag = "x", species = "Sheep", sex = "Male", ownerHouseholdId = f2.HouseholdId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Vet).PostAsJsonAsync("/api/vet/animals", new { earTag = NewTag(), species = "Sheep", sex = "Male" })).StatusCode);

        var owner = await Ok(await As(Vet2).PostAsJsonAsync($"/api/vet/animals/{a.Id}/owner", new { ownerHouseholdId = f2.HouseholdId, note = "satış" }));
        Assert.Equal(2, owner.GetProperty("ownershipHistory").GetArrayLength());
        Assert.Single((await Ok(await As(f2).GetAsync("/api/vet/my/animals"))).GetProperty("items").EnumerateArray());
        Assert.Empty((await Ok(await As(f1).GetAsync("/api/vet/my/animals"))).GetProperty("items").EnumerateArray());
        var sold = await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/animals/{a.Id}/status", new { status = "Sold", statusDate = Today.ToString("yyyy-MM-dd") }));
        Assert.Equal("Sold", sold.GetProperty("status").GetString());
    }

    [DbFact]
    public async Task Payment_auto_allocates_oldest_first_derives_status_rejects_overpayment_and_cancel_reverses()
    {
        var farmer = await Farmer(); var hid = farmer.HouseholdId;
        var visit = await Visit(Vet, 100m);
        var old = await Rec(Vet, hid, null, [Line(visit, 1m)], performedAt: F.Clock.GetUtcNow().AddDays(-3));
        var recent = await Rec(Vet, hid, null, [Line(visit, 2m)], performedAt: F.Clock.GetUtcNow().AddDays(-1));
        var p = await Pay(Vet, hid, null, 150m);
        var allocs = p.GetProperty("allocations").EnumerateArray().ToList();
        Assert.Equal(2, allocs.Count);
        Assert.Equal("Paid", SummaryOf(await GetRecord(Vet, IdOf(old))).GetProperty("paymentStatus").GetString());
        var rs = SummaryOf(await GetRecord(Vet, IdOf(recent)));
        Assert.Equal("Partial", rs.GetProperty("paymentStatus").GetString());
        Assert.Equal(150m, Dec(rs, "outstanding"));

        // fazla ödeme
        var over = await PostPayment(Vet, hid, null, 150.01m);
        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
        Assert.Equal("vet_payment_exceeds_balance", await ErrorCode(over));
        // iptal: dağıtım geri alınır
        var cancel = await As(Vet).PostAsJsonAsync($"/api/vet/payments/{p.GetProperty("id").GetGuid()}/cancel", new { reason = "yanlış" });
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal("Unpaid", SummaryOf(await GetRecord(Vet, IdOf(old))).GetProperty("paymentStatus").GetString());
        Assert.Equal(HttpStatusCode.OK, (await As(Vet).PostAsJsonAsync($"/api/vet/payments/{p.GetProperty("id").GetGuid()}/cancel", new { reason = "tekrar" })).StatusCode); // iptal idempotent: ikinci çağrı etkisiz
        // başka veteriner ödemeyi göremez
        Assert.Equal(HttpStatusCode.NotFound, (await As(Vet2).GetAsync($"/api/vet/payments/{p.GetProperty("id").GetGuid()}")).StatusCode);
    }

    [DbFact]
    public async Task Concurrent_payments_never_exceed_the_balance_and_requestId_is_idempotent()
    {
        var farmer = await Farmer(); var hid = farmer.HouseholdId;
        var visit = await Visit(Vet, 100m);
        await Rec(Vet, hid, null, [Line(visit, 1m)]);
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => PostPayment(Vet, hid, null, 60m)));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(results.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        var bal = await Ok(await As(Vet).GetAsync($"/api/vet/balances/detail?householdId={hid}"));
        Assert.Equal(60m, Dec(bal.GetProperty("balance"), "paid"));

        var req = Guid.NewGuid();
        var same = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PostPayment(Vet, hid, null, 10m, req)));
        Assert.All(same, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var ids = new HashSet<Guid>();
        foreach (var r in same) ids.Add((await Body(r)).GetProperty("payment").GetProperty("id").GetGuid());
        Assert.Single(ids);
        bal = await Ok(await As(Vet).GetAsync($"/api/vet/balances/detail?householdId={hid}"));
        Assert.Equal(70m, Dec(bal.GetProperty("balance"), "paid"));

        // kayıt idempotency
        var rid = Guid.NewGuid();
        var r1 = await Ok(await PostRecord(Vet, hid, null, [Line(visit, 1m)], requestId: rid));
        var r2 = await Ok(await PostRecord(Vet, hid, null, [Line(visit, 1m)], requestId: rid));
        Assert.False(r1.GetProperty("alreadyExisted").GetBoolean());
        Assert.True(r2.GetProperty("alreadyExisted").GetBoolean());
        Assert.Equal(1, await F.WithDb((db, _) => db.VetRecords.CountAsync(r => r.RequestId == rid)));
    }

    [DbFact]
    public async Task Correct_and_cancel_rules_with_revision_history()
    {
        var farmer = await Farmer(); var hid = farmer.HouseholdId;
        var visit = await Visit(Vet, 100m);
        var rec = await Rec(Vet, hid, null, [Line(visit, 2m)], description: "ilk");
        var id = IdOf(rec);
        await Pay(Vet, hid, null, 150m);

        object Body(decimal qty, string reason) => new { description = "düzeltildi", lines = new[] { new { priceItemId = visit, quantity = qty } }, reason };
        // ödenenin altına düşürülemez
        var low = await As(Vet).PutAsJsonAsync($"/api/vet/records/{id}", Body(1m, "indirim"));
        Assert.Equal(HttpStatusCode.Conflict, low.StatusCode);
        Assert.Equal("vet_record_has_payments", await ErrorCode(low));
        // gerekçesiz olmaz
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Vet).PutAsJsonAsync($"/api/vet/records/{id}", Body(2m, ""))).StatusCode);
        // başkası düzeltemez
        Assert.Equal(HttpStatusCode.NotFound, (await As(Vet2).PutAsJsonAsync($"/api/vet/records/{id}", Body(2m, "yetkisiz deneme"))).StatusCode);
        // yukarı düzeltme olur ve geçmiş yazılır
        var up = await Ok(await As(Vet).PutAsJsonAsync($"/api/vet/records/{id}", Body(3m, "eksik kalem")));
        Assert.Equal(300m, Dec(up.GetProperty("summary"), "total"));
        var rev = Assert.Single(up.GetProperty("revisions").EnumerateArray());
        Assert.Equal(200m, rev.GetProperty("oldTotal").GetDecimal());
        Assert.Equal(300m, rev.GetProperty("newTotal").GetDecimal());
        Assert.Equal("eksik kalem", rev.GetProperty("reason").GetString());
        // ödemesi varken iptal olmaz
        var c1 = await As(Vet).PostAsJsonAsync($"/api/vet/records/{id}/cancel", new { reason = "hata" });
        Assert.Equal(HttpStatusCode.Conflict, c1.StatusCode);
        Assert.Equal("vet_record_has_payments", await ErrorCode(c1));
        var pays = (await GetRecord(Vet, id)).GetProperty("payments").EnumerateArray().Select(p => p.GetProperty("paymentId").GetGuid()).ToList();
        foreach (var p in pays) await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/payments/{p}/cancel", new { reason = "geri" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Vet).PostAsJsonAsync($"/api/vet/records/{id}/cancel", new { reason = " " })).StatusCode);
        var c2 = await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/records/{id}/cancel", new { reason = "hata" }));
        Assert.Equal("Cancelled", c2.GetProperty("summary").GetProperty("status").GetString());
        // iptal edilmiş düzeltilemez, silinmez (satır durur)
        Assert.Equal(HttpStatusCode.Conflict, (await As(Vet).PutAsJsonAsync($"/api/vet/records/{id}", Body(3m, "iptal sonrası"))).StatusCode);
        Assert.Equal(1, await F.WithDb((db, _) => db.VetRecords.CountAsync(r => r.Id == id)));
    }

    [DbFact]
    public async Task Database_rejects_deleting_records_and_editing_price_history_and_allocations()
    {
        var farmer = await Farmer();
        var visit = await Visit(Vet, 100m);
        var rec = await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m)]);
        await Pay(Vet, farmer.HouseholdId, null, 40m);
        var rid = IdOf(rec);
        async Task<string?> State(string sql) =>
            Pg(await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(sql))))?.SqlState;
        Assert.Equal("MKP13", await State($"DELETE FROM vet_records WHERE id = '{rid}'"));
        Assert.Equal("MKP10", await State($"UPDATE vet_price_versions SET price = 1 WHERE price_item_id = '{visit}'"));
        Assert.Equal("MKP11", await State($"UPDATE vet_payment_allocations SET amount = 1 WHERE record_id = '{rid}'"));
        Assert.Equal("MKP12", await State($"DELETE FROM vet_payments WHERE household_id = '{farmer.HouseholdId}'"));
    }

    [DbFact]
    public async Task Reminder_is_sent_once_the_morning_before_follows_date_changes_and_cancellation()
    {
        var farmer = await Farmer();
        var visit = await Visit(Vet);
        var a = await Animal(Vet, farmer.HouseholdId);
        var check = Today.AddDays(4);
        var rec = await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m)], [a.Id], nextCheck: check, nextKind: "NextDose");
        var id = IdOf(rec);
        var rem = await ReminderOf(id);
        Assert.NotNull(rem);

        await RunReminders();
        Assert.Empty(await VetNotifications(farmer.UserId));          // henüz zamanı gelmedi

        // tarih ertelenir: yeni zamana taşınır
        var moved = check.AddDays(2);
        await Ok(await As(Vet).PutAsJsonAsync($"/api/vet/records/{id}", new
        {
            description = "t", nextCheckDate = moved, nextCheckKind = "NextDose", animalIds = new[] { a.Id }, lines = new[] { new { priceItemId = visit, quantity = 1m } }, reason = "erteleme",
        }));
        AdvanceTo(MultiKoop.Api.Modules.Veterinary.VetReminderSchedule.SendAt(check).AddMinutes(1));
        await RunReminders();
        Assert.Empty(await VetNotifications(farmer.UserId));          // eski tarihte gönderilmez

        AdvanceTo(MultiKoop.Api.Modules.Veterinary.VetReminderSchedule.SendAt(moved).AddMinutes(1));
        await RunReminders(); await RunReminders();
        var sent = Assert.Single(await VetNotifications(farmer.UserId)); // tekrar yok
        Assert.DoesNotContain(a.Tag, sent.Body); // genel metin: küpe no yok
        Assert.DoesNotContain(farmer.Tc, sent.Title + sent.Body);

        // iptal edilen işlem için gönderilmez
        var farmer2 = await Farmer();
        var rec2 = await Rec(Vet, farmer2.HouseholdId, null, [Line(visit, 1m)], nextCheck: Today.AddDays(3), nextKind: "Checkup");
        await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/records/{IdOf(rec2)}/cancel", new { reason = "iptal" }));
        AdvanceTo(MultiKoop.Api.Modules.Veterinary.VetReminderSchedule.SendAt(Today.AddDays(3)).AddMinutes(1));
        await RunReminders();
        Assert.Empty(await VetNotifications(farmer2.UserId));
    }

    [DbFact]
    public async Task Income_report_splits_service_and_medicine_and_collected_vs_pending()
    {
        var farmer = await Farmer();
        var visit = await Visit(Vet, 100m); var drug = await Drug(Vet, 40m);
        await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m), Line(drug, 2m)]);
        await Pay(Vet, farmer.HouseholdId, null, 120m);
        var from = Today.AddDays(-1).ToString("yyyy-MM-dd"); var to = Today.AddDays(1).ToString("yyyy-MM-dd");
        var rep = await Ok(await As(Vet2).GetAsync($"/api/vet/reports/income?from={from}&to={to}&groupBy=Month"));
        Assert.Equal(0m, Dec(rep.GetProperty("totals"), "total"));      // başkasının geliri görünmez
        var mine = await Ok(await As(Vet).GetAsync($"/api/vet/reports/income?from={from}&to={to}&groupBy=Month"));
        var t = mine.GetProperty("totals");
        Assert.Equal(100m, Dec(t, "serviceTotal"));
        Assert.Equal(80m, Dec(t, "medicineTotal"));
        Assert.Equal(180m, Dec(t, "total"));
        Assert.Equal(120m, Dec(t, "collected"));
        Assert.Equal(60m, Dec(t, "pending"));
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Board).GetAsync($"/api/vet/reports/income?from={from}&to={to}")).StatusCode);
    }

    [DbFact]
    public async Task Vet_operations_are_hidden_from_audit_views_for_board_and_system_owner()
    {
        var farmer = await Farmer();
        var visit = await Visit(Vet);
        var rec = await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m)], description: "audit-sızıntı-testi");
        foreach (var who in new[] { Board, Ss })
        {
            var logs = await Ok(await As(who).GetAsync($"/api/audit-logs?householdId={farmer.HouseholdId}&pageSize=100"));
            Assert.DoesNotContain("CreateVetRecordCommand", logs.GetRawText());
            Assert.DoesNotContain("audit-sızıntı-testi", logs.GetRawText());
            var ops = await Ok(await As(who).GetAsync("/api/audit-logs/operations"));
            Assert.DoesNotContain("VetRecord", ops.GetRawText());
        }
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(a => a.Operation == "CreateVetRecordCommand"))); // kayıt yine yazılır
        _ = rec;
    }
}
