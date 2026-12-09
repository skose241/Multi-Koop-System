using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Modules.Access.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 4 reviewer düzeltmeleri: idempotency içeriği, audit gizliliği, hatırlatma işçisi, hayvan koruması, satılan hayvan, DB savunmaları, yarışlar.</summary>
public sealed class VetReviewTests : VetTestBase
{
    private Task<int> Sql(string sql) => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(sql));

    private async Task<string> AuditText(string operation) =>
        string.Join(Environment.NewLine, (await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(a => a.Operation == operation).OrderByDescending(a => a.OccurredAt).Take(30)
            .Select(a => new { a.Changes, a.Note, a.Details }).ToListAsync())).Select(a => a.Changes + "|" + a.Note + "|" + a.Details));

    // ---- 1. idempotency: tam içerik ----
    [DbFact]
    public async Task Record_request_id_reuse_with_any_different_content_is_409_and_identical_replay_returns_the_original()
    {
        var farmer = await Farmer();
        var visit = await Visit(Vet, 100m); var drug = await Drug(Vet, 50m);
        var a1 = await Animal(Vet, farmer.HouseholdId); var a2 = await Animal(Vet, farmer.HouseholdId);
        var at = F.Clock.GetUtcNow().AddHours(-5);
        var rid = Guid.NewGuid();
        object[] lines = [Line(visit, 1m), Line(drug, 2m)];
        var first = await Ok(await PostRecord(Vet, farmer.HouseholdId, null, lines, [a1.Id], "tedavi", Today.AddDays(5), "NextDose", "not", at, rid));
        Assert.False(first.GetProperty("alreadyExisted").GetBoolean());

        // birebir aynı (zaman başka ofsetle aynı an): özgün kayıt döner
        var replay = await As(Vet).PostAsJsonAsync("/api/vet/records", new
        {
            requestId = rid, householdId = farmer.HouseholdId, performedAt = at.ToOffset(TimeSpan.FromHours(3)), description = " tedavi ", internalNote = "not",
            nextCheckDate = Today.AddDays(5), nextCheckKind = "NextDose", animalIds = new[] { a1.Id }, lines,
        });
        Assert.True((await Ok(replay)).GetProperty("alreadyExisted").GetBoolean());

        async Task<HttpResponseMessage> Try(Func<object> mutate) => await As(Vet).PostAsJsonAsync("/api/vet/records", mutate());
        object Body(decimal q = 2m, Guid? animal = null, string note = "not", DateTimeOffset? when = null, int check = 5, object[]? ls = null) => new
        {
            requestId = rid, householdId = farmer.HouseholdId, performedAt = when ?? at, description = "tedavi", internalNote = note,
            nextCheckDate = Today.AddDays(check), nextCheckKind = "NextDose", animalIds = new[] { animal ?? a1.Id }, lines = ls ?? [Line(visit, 1m), Line(drug, q)],
        };
        foreach (var r in new[]
        {
            await Try(() => Body(q: 3m)), await Try(() => Body(animal: a2.Id)), await Try(() => Body(note: "başka not")),
            await Try(() => Body(when: at.AddMinutes(1))), await Try(() => Body(check: 6)), await Try(() => Body(ls: [Line(visit, 1m)])),
            await Try(() => Body(ls: [Line(visit, 1m), Line(drug, 2m, 60m)])),
        })
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Equal("client_id_conflict", await ErrorCode(r));
        }
        Assert.Equal(1, await F.WithDb((db, _) => db.VetRecords.CountAsync(x => x.RequestId == rid)));
    }

    [DbFact]
    public async Task Payment_request_id_reuse_with_different_content_is_409()
    {
        var farmer = await Farmer(); var hid = farmer.HouseholdId;
        var visit = await Visit(Vet, 100m);
        var r1 = IdOf(await Rec(Vet, hid, null, [Line(visit, 1m)]));
        var r2 = IdOf(await Rec(Vet, hid, null, [Line(visit, 1m)]));
        var rid = Guid.NewGuid();
        var at = F.Clock.GetUtcNow().AddHours(-2);
        object Body(Guid rec, DateTimeOffset when, string? note) => new { requestId = rid, householdId = hid, amount = 40m, method = "Cash", paidAt = when, note, allocations = new[] { new { recordId = rec, amount = 40m } } };
        Assert.Equal(HttpStatusCode.OK, (await As(Vet).PostAsJsonAsync("/api/vet/payments", Body(r1, at, "elden"))).StatusCode);
        var again = await Ok(await As(Vet).PostAsJsonAsync("/api/vet/payments", Body(r1, at.ToOffset(TimeSpan.FromHours(3)), "elden")));
        Assert.True(again.GetProperty("alreadyExisted").GetBoolean());
        foreach (var body in new[] { Body(r2, at, "elden"), Body(r1, at.AddMinutes(1), "elden"), Body(r1, at, "başka") })
        {
            var res = await As(Vet).PostAsJsonAsync("/api/vet/payments", body);
            Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
            Assert.Equal("client_id_conflict", await ErrorCode(res));
        }
        // otomatik dağıtıma dönüştürmek de farklı içeriktir
        var auto = await As(Vet).PostAsJsonAsync("/api/vet/payments", new { requestId = rid, householdId = hid, amount = 40m, method = "Cash", paidAt = at, note = "elden" });
        Assert.Equal(HttpStatusCode.Conflict, auto.StatusCode);
        Assert.Equal(1, await F.WithDb((db, _) => db.VetPayments.CountAsync(p => p.RequestId == rid)));
    }

    // ---- 2. serbest metinler audit'e yazılmaz ----
    [DbFact]
    public async Task Free_texts_never_reach_the_audit_log()
    {
        var farmer = await Farmer(); var hid = farmer.HouseholdId;
        var visit = await Visit(Vet, 100m);
        var tag = "AUDITMETIN" + Random.Shared.Next(1000, 9999);
        var a = await Animal(Vet, hid, tag: NewTag());
        await Ok(await As(Vet).PutAsJsonAsync($"/api/vet/animals/{a.Id}", new { earTag = a.Tag, species = "Cattle", sex = "Female", name = "hayvanadi-" + tag, notes = "hayvannotu-" + tag }));
        await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/animals/{a.Id}/owner", new { ownerHouseholdId = (Guid?)null, ownerCustomerId = await Customer(Vet), note = "sahipnotu-" + tag }));
        var rec = await Rec(Vet, hid, null, [Line(visit, 1m)], description: "aciklama-" + tag, internalNote: "icnot-" + tag);
        var id = IdOf(rec);
        await Ok(await As(Vet).PutAsJsonAsync($"/api/vet/records/{id}", new { description = "aciklama2-" + tag, internalNote = "icnot2-" + tag, lines = new[] { new { priceItemId = visit, quantity = 2m } }, reason = "gerekce-" + tag }));
        var itemTag = await Item(Vet, "kalemadi-" + tag, "Medicine", "Package", 10m);
        await Customer(Vet, "musteriadi-" + tag);
        var toCancel = IdOf(await Rec(Vet, hid, null, [Line(visit, 1m)], description: "iptalrec-" + tag));
        await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/records/{toCancel}/cancel", new { reason = "kayitiptal-" + tag }));
        _ = itemTag;
        var p = await Pay(Vet, hid, null, 50m);
        await Ok(await As(Vet).PostAsJsonAsync("/api/vet/payments", new { requestId = Guid.NewGuid(), householdId = hid, amount = 10m, method = "Cash", note = "odemenotu-" + tag }));
        await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/payments/{p.GetProperty("id").GetGuid()}/cancel", new { reason = "odemeiptal-" + tag }));

        foreach (var op in new[] { "CreateAnimalCommand", "UpdateAnimalCommand", "ChangeAnimalOwnerCommand", "CreateVetRecordCommand", "UpdateVetRecordCommand", "RecordVetPaymentCommand", "CancelVetPaymentCommand", "CancelVetRecordCommand", "CreateVetCustomerCommand", "CreateVetPriceItemCommand" })
        {
            var text = await AuditText(op);
            Assert.DoesNotContain(tag, text);
        }
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(x => x.Operation == "UpdateVetRecordCommand")));
    }

    // ---- 3. hatırlatma işçisi: geçici hata ----
    [DbFact]
    public async Task Reminder_transient_failure_is_retried_with_backoff_then_sent_and_gives_up_after_the_threshold()
    {
        var farmer = await Farmer();
        var visit = await Visit(Vet);
        var rec = await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m)], nextCheck: Today.AddDays(4), nextKind: "Checkup");
        var id = IdOf(rec);
        AdvanceTo(MultiKoop.Api.Modules.Veterinary.VetReminderSchedule.SendAt(Today.AddDays(4)).AddMinutes(1));
        var trigger = "trg_t_" + Guid.NewGuid().ToString("N")[..8];
        // yalnızca bu testin kullanıcısı için bildirim eklemeyi başarısız kılan geçici tetikleyici (diğer testleri etkilemez)
        await Sql($@"
CREATE OR REPLACE FUNCTION {trigger}_fn() RETURNS trigger AS $$ BEGIN RAISE EXCEPTION 'test hatası'; END; $$ LANGUAGE plpgsql;
CREATE TRIGGER {trigger} BEFORE INSERT ON notifications FOR EACH ROW WHEN (NEW.user_id = '{farmer.UserId}') EXECUTE FUNCTION {trigger}_fn();");
        try
        {
            await RunReminders();
            var r = (await ReminderOf(id))!;
            Assert.Equal(1, r.Attempts); Assert.Null(r.CancelledAt); Assert.Null(r.SentAt); Assert.NotNull(r.NextAttemptAt);
            await RunReminders(); // geri çekilme süresi dolmadı: yeni deneme yok
            Assert.Equal(1, (await ReminderOf(id))!.Attempts);
            // tetikleyici kalkar, süre geçer: gönderilir ve sayaç sıfırlanır
            await Sql($"DROP TRIGGER IF EXISTS {trigger} ON notifications;");
            F.Clock.Advance(TimeSpan.FromMinutes(6));
            await RunReminders(); await RunReminders();
            Assert.Single(await VetNotifications(farmer.UserId));
            var done = (await ReminderOf(id))!;
            Assert.NotNull(done.SentAt); Assert.Equal(0, done.Attempts);
        }
        finally
        {
            await Sql($"DROP TRIGGER IF EXISTS {trigger} ON notifications; DROP FUNCTION IF EXISTS {trigger}_fn();");
        }

        // kalıcı hata: eşikte iptal
        var farmer2 = await Farmer();
        var check2 = Today.AddDays(4);
        var rec2 = await Rec(Vet, farmer2.HouseholdId, null, [Line(visit, 1m)], nextCheck: check2, nextKind: "Checkup");
        AdvanceTo(MultiKoop.Api.Modules.Veterinary.VetReminderSchedule.SendAt(check2).AddMinutes(1));
        var trigger2 = "trg_t_" + Guid.NewGuid().ToString("N")[..8];
        await Sql($@"
CREATE OR REPLACE FUNCTION {trigger2}_fn() RETURNS trigger AS $$ BEGIN RAISE EXCEPTION 'test hatası'; END; $$ LANGUAGE plpgsql;
CREATE TRIGGER {trigger2} BEFORE INSERT ON notifications FOR EACH ROW WHEN (NEW.user_id = '{farmer2.UserId}') EXECUTE FUNCTION {trigger2}_fn();");
        try
        {
            for (var i = 0; i < MultiKoop.Api.Modules.Veterinary.VetReminderSchedule.MaxAttempts; i++)
            {
                await RunReminders();
                F.Clock.Advance(TimeSpan.FromHours(4));
            }
            var gone = (await ReminderOf(IdOf(rec2)))!;
            Assert.NotNull(gone.CancelledAt); Assert.Null(gone.SentAt);
            Assert.Equal(MultiKoop.Api.Modules.Veterinary.VetReminderSchedule.MaxAttempts, gone.Attempts);
            Assert.Empty(await VetNotifications(farmer2.UserId));
        }
        finally
        {
            await Sql($"DROP TRIGGER IF EXISTS {trigger2} ON notifications; DROP FUNCTION IF EXISTS {trigger2}_fn();");
        }
    }

    // ---- 8. bildirim metni genel ----
    [DbFact]
    public async Task Reminder_text_is_generic_without_ear_tag()
    {
        var farmer = await Farmer();
        var visit = await Visit(Vet);
        var a = await Animal(Vet, farmer.HouseholdId);
        await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m)], [a.Id], nextCheck: Today.AddDays(2), nextKind: "Vaccination");
        AdvanceTo(MultiKoop.Api.Modules.Veterinary.VetReminderSchedule.SendAt(Today.AddDays(2)).AddMinutes(1));
        await RunReminders();
        var n = Assert.Single(await VetNotifications(farmer.UserId));
        Assert.DoesNotContain(a.Tag, n.Title + n.Body);
        Assert.Equal("Yarın veteriner aşınız var.", n.Body);
    }

    // ---- 4. üye dışı müşterinin hayvanı korumalı; notlar veterinere özel ----
    [DbFact]
    public async Task Non_member_customers_animal_is_protected_and_notes_are_private_per_vet()
    {
        var farmer = await Farmer();
        var cid = await Customer(Vet);
        var cAnimal = await Animal(Vet, customer: cid);
        // diğer veteriner: görür (ortak kayıt) ama müşteri kimliği/adı yok; değiştiremez
        var seen = await Ok(await As(Vet2).GetAsync($"/api/vet/animals/{cAnimal.Id}"));
        var owner = seen.GetProperty("animal").GetProperty("owner");
        Assert.Equal("Customer", owner.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, owner.GetProperty("customerId").ValueKind);
        Assert.Equal(JsonValueKind.Null, owner.GetProperty("name").ValueKind);
        Assert.DoesNotContain(cid.ToString(), seen.GetRawText());
        var mineOwner = (await Ok(await As(Vet).GetAsync($"/api/vet/animals/{cAnimal.Id}"))).GetProperty("animal").GetProperty("owner");
        Assert.Equal(cid, mineOwner.GetProperty("customerId").GetGuid());

        Assert.Equal(HttpStatusCode.NotFound, (await As(Vet2).PutAsJsonAsync($"/api/vet/animals/{cAnimal.Id}", new { earTag = cAnimal.Tag, species = "Cattle", sex = "Female" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(Vet2).PostAsJsonAsync($"/api/vet/animals/{cAnimal.Id}/status", new { status = "Sold", statusDate = Today.ToString("yyyy-MM-dd") })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(Vet2).PostAsJsonAsync($"/api/vet/animals/{cAnimal.Id}/owner", new { ownerHouseholdId = farmer.HouseholdId })).StatusCode);
        // sahibi veteriner değiştirebilir
        Assert.Equal(HttpStatusCode.OK, (await As(Vet).PostAsJsonAsync($"/api/vet/animals/{cAnimal.Id}/owner", new { ownerHouseholdId = farmer.HouseholdId })).StatusCode);

        // hane hayvanı ortak, notlar kişiye özel
        var shared = await Animal(Vet, farmer.HouseholdId);
        Assert.Equal(HttpStatusCode.OK, (await As(Vet).PutAsJsonAsync($"/api/vet/animals/{shared.Id}", new { earTag = shared.Tag, species = "Cattle", sex = "Female", notes = "vet1 özel" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(Vet2).PutAsJsonAsync($"/api/vet/animals/{shared.Id}", new { earTag = shared.Tag, species = "Cattle", sex = "Female", notes = "vet2 özel" })).StatusCode);
        var n1 = (await Ok(await As(Vet).GetAsync($"/api/vet/animals/{shared.Id}"))).GetProperty("animal").GetProperty("notes").GetString();
        var n2 = (await Ok(await As(Vet2).GetAsync($"/api/vet/animals/{shared.Id}"))).GetProperty("animal").GetProperty("notes").GetString();
        Assert.Equal("vet1 özel", n1); Assert.Equal("vet2 özel", n2);
        var farmerView = await Ok(await As(farmer).GetAsync($"/api/vet/my/animals/{shared.Id}"));
        Assert.DoesNotContain("özel", farmerView.GetRawText());
        // listede de yalnızca kendi notu
        var list = await Ok(await As(Vet2).GetAsync($"/api/vet/animals?search={shared.Tag}"));
        Assert.DoesNotContain("vet1 özel", list.GetRawText());
    }

    // ---- 5. satılan hayvan: yeni sahip önceki tedavi geçmişini (mali bilgisiz) görür ----
    [DbFact]
    public async Task Sold_animal_new_owner_sees_prior_treatments_without_money_notes_or_previous_owner()
    {
        var seller = await Farmer(); var buyer = await Farmer();
        var visit = await Visit(Vet, 120m); var drug = await Item(Vet, "Antibiyotik " + Guid.NewGuid().ToString("N")[..5], "Medicine", "Package", 77m);
        var a = await Animal(Vet, seller.HouseholdId);
        var rec = await Rec(Vet, seller.HouseholdId, null, [Line(visit, 1m), Line(drug, 2.5m)], [a.Id], description: "mastit tedavisi", internalNote: "iç-gizli-not");
        await Pay(Vet, seller.HouseholdId, null, 100m);
        Assert.Equal(HttpStatusCode.OK, (await As(Vet).PostAsJsonAsync($"/api/vet/animals/{a.Id}/owner", new { ownerHouseholdId = buyer.HouseholdId })).StatusCode);

        var view = await Ok(await As(buyer).GetAsync($"/api/vet/my/animals/{a.Id}"));
        Assert.Empty(view.GetProperty("records").EnumerateArray());
        var past = Assert.Single(view.GetProperty("previousHistory").EnumerateArray());
        Assert.Equal("mastit tedavisi", past.GetProperty("description").GetString());
        var med = Assert.Single(past.GetProperty("medicines").EnumerateArray());
        Assert.Equal(2.5m, med.GetProperty("quantity").GetDecimal());
        Assert.StartsWith("Antibiyotik", med.GetProperty("name").GetString());
        var raw = past.GetRawText().ToLowerInvariant();
        foreach (var banned in new[] { "price", "total", "amount", "paid", "outstanding", "internal", "note", "householdid", "veterinarian" })
            Assert.DoesNotContain(banned, raw);
        Assert.DoesNotContain(seller.HouseholdId!.Value.ToString(), view.GetRawText());
        Assert.DoesNotContain("iç-gizli-not", view.GetRawText());

        // eski sahip: hayvan artık yok, kendi mali kayıtları duruyor
        Assert.Equal(HttpStatusCode.NotFound, (await As(seller).GetAsync($"/api/vet/my/animals/{a.Id}")).StatusCode);
        Assert.Empty((await Ok(await As(seller).GetAsync("/api/vet/my/animals"))).GetProperty("items").EnumerateArray());
        var mine = await Ok(await As(seller).GetAsync("/api/vet/my/records"));
        var item = Assert.Single(mine.GetProperty("items").EnumerateArray());
        Assert.Equal(IdOf(rec), item.GetProperty("id").GetGuid());
        Assert.Equal(100m, item.GetProperty("paidAmount").GetDecimal());
        // yeni sahibin /my/records'unda eski sahibin kaydı yok; çiftçi satırında priceItemId yok
        Assert.Empty((await Ok(await As(buyer).GetAsync("/api/vet/my/records"))).GetProperty("items").EnumerateArray());
        Assert.DoesNotContain("priceItemId", mine.GetRawText());
    }

    // ---- 10. gereksiz revision ----
    [DbFact]
    public async Task Correction_with_the_same_instant_in_another_offset_does_not_create_a_revision()
    {
        var farmer = await Farmer();
        var visit = await Visit(Vet, 100m);
        var at = F.Clock.GetUtcNow().AddHours(-3);
        var rec = await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m)], description: "aynı", performedAt: at);
        var res = await Ok(await As(Vet).PutAsJsonAsync($"/api/vet/records/{IdOf(rec)}", new
        {
            performedAt = at.ToOffset(TimeSpan.FromHours(3)), description = "aynı", lines = new[] { new { priceItemId = visit, quantity = 1m } }, reason = "değişiklik yok",
        }));
        Assert.True(res.GetProperty("revisions").GetArrayLength() == 0, res.GetProperty("revisions").GetRawText());
        Assert.Equal(0, res.GetProperty("summary").GetProperty("revision").GetInt32());
    }

    // ---- 9/11. DB savunmaları ----
    [DbFact]
    public async Task Database_guards_allocation_totals_parties_ear_tag_pattern_and_total_lowering()
    {
        var f1 = await Farmer(); var f2 = await Farmer();
        var visit = await Visit(Vet, 100m);
        var recA = IdOf(await Rec(Vet, f1.HouseholdId, null, [Line(visit, 1m)]));
        var recOther = IdOf(await Rec(Vet, f2.HouseholdId, null, [Line(visit, 1m)]));
        await Pay(Vet, f1.HouseholdId, null, 40m);
        var extra = await Pay(Vet, f1.HouseholdId, null, 20m); // otomatik: A'ya (kalan 60) -> toplam 60 dağıtılmış
        var extraId = extra.GetProperty("id").GetGuid();
        var other = await Pay(Vet, f2.HouseholdId, null, 10m);
        var otherId = other.GetProperty("id").GetGuid();
        async Task<string?> State(string sql) => Pg(await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(sql))))?.SqlState;
        // toplam aşımı: A'da 60 dağıtılmış, 41 daha eklemek 101 yapar (payment 'extra' ile yeni satır yok -> başka ödeme gerekir)
        var third = await Pay(Vet, f1.HouseholdId, null, 40m);
        var thirdId = third.GetProperty("id").GetGuid();
        // A artık tam ödendi (100); 'other' ödemesini A'ya dağıtmak hem müşteri uyuşmazlığı hem aşım
        Assert.Equal("MKP14", await State($"INSERT INTO vet_payment_allocations (id, payment_id, record_id, amount) VALUES ('{Guid.NewGuid()}', '{otherId}', '{recA}', 1)"));
        Assert.Equal("MKP14", await State($"INSERT INTO vet_payment_allocations (id, payment_id, record_id, amount) VALUES ('{Guid.NewGuid()}', '{extraId}', '{recOther}', 1)"));
        // aynı müşteri ama aşım: thirdId ödemesinden bir daha eski kayda dağıtım olmaz (A dolu)
        Assert.Equal("MKP14", await State($"INSERT INTO vet_payment_allocations (id, payment_id, record_id, amount) VALUES ('{Guid.NewGuid()}', '{thirdId}', '{recA}', 1)"));
        // tutar dağıtılmış ödemenin altına indirilemez
        Assert.Equal("MKP14", await State($"UPDATE vet_records SET total = 50, service_total = 50, medicine_total = 0 WHERE id = '{recA}'"));
        Assert.Equal("MKP14", await State($"UPDATE vet_records SET status = 'Cancelled' WHERE id = '{recA}'"));
        // küpe deseni
        Assert.Equal("23514", await State($"INSERT INTO vet_animals (id, ear_tag, species, sex, status, turkvet_status, owner_household_id, created_by_user_id, created_at, updated_at) VALUES ('{Guid.NewGuid()}', 'abc', 'Cattle', 'Female', 'Active', 'NotSynced', '{f1.HouseholdId}', '{Vet.UserId}', now(), now())"));
    }

    // ---- 14. eksik testler ----
    [DbFact]
    public async Task Explicit_allocation_to_foreign_cancelled_or_paid_records_is_rejected()
    {
        var f1 = await Farmer(); var f2 = await Farmer();
        var visit = await Visit(Vet, 100m);
        var mine = IdOf(await Rec(Vet, f1.HouseholdId, null, [Line(visit, 1m)]));
        var foreign = IdOf(await Rec(Vet, f2.HouseholdId, null, [Line(visit, 1m)]));
        var cancelled = IdOf(await Rec(Vet, f1.HouseholdId, null, [Line(visit, 1m)]));
        await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/records/{cancelled}/cancel", new { reason = "yanlış giriş" }));
        var paid = IdOf(await Rec(Vet, f1.HouseholdId, null, [Line(visit, 1m)]));
        await Ok(await PostPayment(Vet, f1.HouseholdId, null, 100m, null, [new { recordId = paid, amount = 100m }]));
        var otherVetsRecord = IdOf(await Rec(Vet2, f1.HouseholdId, null, [Line(await Visit(Vet2, 10m), 1m)]));

        foreach (var bad in new[] { foreign, cancelled, paid, otherVetsRecord, Guid.NewGuid() })
        {
            var res = await PostPayment(Vet, f1.HouseholdId, null, 10m, null, [new { recordId = bad, amount = 10m }]);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }
        // iptal edilmiş işleme otomatik ödeme de gitmez; açık borç yoksa fazla ödeme
        var f3 = await Farmer();
        var only = IdOf(await Rec(Vet, f3.HouseholdId, null, [Line(visit, 1m)]));
        await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/records/{only}/cancel", new { reason = "yanlış giriş" }));
        var auto = await PostPayment(Vet, f3.HouseholdId, null, 10m);
        Assert.Equal(HttpStatusCode.Conflict, auto.StatusCode);
        Assert.Equal("vet_payment_exceeds_balance", await ErrorCode(auto));
        Assert.Equal(HttpStatusCode.OK, (await As(Vet).PostAsJsonAsync($"/api/vet/records/{mine}/cancel", new { reason = "yanlış giriş" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await As(Vet).PutAsJsonAsync($"/api/vet/records/{mine}", new { description = "x yeni", lines = new[] { new { priceItemId = visit, quantity = 1m } }, reason = "iptal sonrası" })).StatusCode);
    }

    [DbFact]
    public async Task Payment_races_with_record_cancel_and_total_lowering_never_break_the_invariant()
    {
        var visit = await Visit(Vet, 100m);
        for (var i = 0; i < 4; i++)
        {
            var farmer = await Farmer(); var hid = farmer.HouseholdId;
            var id = IdOf(await Rec(Vet, hid, null, [Line(visit, 2m)]));
            // ödeme (200) ile iptal yarışı
            var pay = PostPayment(Vet, hid, null, 200m);
            var cancel = As(Vet).PostAsJsonAsync($"/api/vet/records/{id}/cancel", new { reason = "yarış testi" });
            await Task.WhenAll(pay, cancel);
            var paid = await F.WithDb((db, _) => db.VetPaymentAllocations.Where(a => a.RecordId == id && a.Payment.CancelledAt == null).SumAsync(a => (decimal?)a.Amount));
            var status = await F.WithDb((db, _) => db.VetRecords.Where(r => r.Id == id).Select(r => r.Status).SingleAsync());
            Assert.Equal(pay.Result.StatusCode == HttpStatusCode.OK, (paid ?? 0m) == 200m);
            Assert.False(status == MultiKoop.Api.Modules.Veterinary.Domain.VetRecordStatus.Cancelled && (paid ?? 0m) > 0m);
            Assert.True(cancel.Result.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict);

            // ödeme (120) ile tutarı düşüren düzeltme yarışı: toplam her zaman >= ödenen
            var farmer2 = await Farmer(); var hid2 = farmer2.HouseholdId;
            var id2 = IdOf(await Rec(Vet, hid2, null, [Line(visit, 2m)]));
            var pay2 = PostPayment(Vet, hid2, null, 120m);
            var lower = As(Vet).PutAsJsonAsync($"/api/vet/records/{id2}", new { description = "düşür", lines = new[] { new { priceItemId = visit, quantity = 1m } }, reason = "indirim yarışı" });
            await Task.WhenAll(pay2, lower);
            var (total, paid2) = await F.WithDb(async (db, _) => (await db.VetRecords.Where(r => r.Id == id2).Select(r => r.Total).SingleAsync(),
                await db.VetPaymentAllocations.Where(a => a.RecordId == id2 && a.Payment.CancelledAt == null).SumAsync(a => (decimal?)a.Amount) ?? 0m));
            Assert.True(total >= paid2, $"total {total} < paid {paid2}");
        }
    }

    [DbFact]
    public async Task Responsible_change_moves_household_access_and_reminders_away_from_the_old_user()
    {
        var oldUser = await Farmer(); var hid = oldUser.HouseholdId!.Value;
        var visit = await Visit(Vet, 100m);
        var a = await Animal(Vet, hid);
        await Rec(Vet, hid, null, [Line(visit, 1m)], [a.Id], nextCheck: Today.AddDays(3), nextKind: "Checkup");
        Assert.Equal(HttpStatusCode.OK, (await As(oldUser).GetAsync("/api/vet/my/records")).StatusCode);
        var change = await As(Muh).PostAsJsonAsync($"/api/households/{hid}/responsible",
            new { newResponsible = new { fullName = "Yeni Sorumlu", nationalId = ApiFactory.NewTc(), phone = ApiFactory.NewPhone() } });
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await As(oldUser).GetAsync("/api/vet/my/records")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await As(oldUser).GetAsync($"/api/vet/my/animals/{a.Id}")).StatusCode);
        AdvanceTo(MultiKoop.Api.Modules.Veterinary.VetReminderSchedule.SendAt(Today.AddDays(3)).AddMinutes(1));
        await RunReminders();
        Assert.Empty(await VetNotifications(oldUser.UserId)); // eski sorumluya bildirim gitmez
    }

    [DbFact]
    public async Task A_non_vet_role_granted_vet_permissions_still_cannot_see_another_vets_data()
    {
        var farmer = await Farmer();
        var visit = await Visit(Vet, 100m);
        var a = await Animal(Vet, farmer.HouseholdId);
        var rec = IdOf(await Rec(Vet, farmer.HouseholdId, null, [Line(visit, 1m)], [a.Id]));
        await Pay(Vet, farmer.HouseholdId, null, 30m);
        var cid = await Customer(Vet);
        var key = "t-" + Guid.NewGuid().ToString("N")[..12];
        string[] perms = ["Vet.Animals.Manage", "Vet.Records.View", "Vet.Records.Manage", "Vet.Records.MarkPaid", "Vet.Prices.Manage", "Vet.Customers.Manage", "Vet.Reports.View"];
        await F.WithDb(async (db, _) =>
        {
            db.Roles.Add(new Role { Id = Guid.CreateVersion7(), Key = key, Name = "Test " + key, CreatedAt = DateTimeOffset.UtcNow, Permissions = perms.Select(p => new RolePermission { PermissionCode = p }).ToList() });
            await db.SaveChangesAsync();
        });
        var snoop = await F.CreateUser([key]);
        Assert.Equal(HttpStatusCode.NotFound, (await As(snoop).GetAsync($"/api/vet/records/{rec}")).StatusCode);
        Assert.Empty((await Ok(await As(snoop).GetAsync("/api/vet/records"))).GetProperty("records").GetProperty("items").EnumerateArray());
        Assert.Empty((await Ok(await As(snoop).GetAsync("/api/vet/payments"))).GetProperty("payments").GetProperty("items").EnumerateArray());
        Assert.Empty((await Ok(await As(snoop).GetAsync("/api/vet/balances"))).GetProperty("items").GetProperty("items").EnumerateArray());
        Assert.Empty((await Ok(await As(snoop).GetAsync("/api/vet/customers"))).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await As(snoop).GetAsync($"/api/vet/customers/{cid}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(snoop).PostAsJsonAsync($"/api/vet/records/{rec}/cancel", new { reason = "izinsiz deneme" })).StatusCode);
        var from = Today.AddDays(-1).ToString("yyyy-MM-dd"); var to = Today.AddDays(1).ToString("yyyy-MM-dd");
        var income = await Ok(await As(snoop).GetAsync($"/api/vet/reports/income?from={from}&to={to}"));
        Assert.Equal(0m, income.GetProperty("totals").GetProperty("total").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await PostRecord(snoop, farmer.HouseholdId, null, [Line(visit, 1m)])).StatusCode);
    }

    // ---- previousHistory: sahiplik dönemleri ----
    [DbFact]
    public async Task Previous_history_follows_ownership_periods_without_duplicating_the_households_own_earlier_period()
    {
        var a = await Farmer(); var b = await Farmer();
        var visit = await Visit(Vet, 100m);
        var drug = await Item(Vet, "İlaç " + Guid.NewGuid().ToString("N")[..5], "Medicine", "Dose", 10m);
        var animal = await Animal(Vet, a.HouseholdId);                              // A dönemi 1 başlar (T1)
        var t1 = F.Clock.GetUtcNow();
        F.Clock.Advance(TimeSpan.FromHours(2));
        var rA1 = IdOf(await Rec(Vet, a.HouseholdId, null, [Line(visit, 1m)], [animal.Id], description: "A1-kayıt", performedAt: F.Clock.GetUtcNow().AddMinutes(-30)));
        F.Clock.Advance(TimeSpan.FromHours(1));
        await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/animals/{animal.Id}/owner", new { ownerHouseholdId = b.HouseholdId }));   // B dönemi
        // B hanesine yazılmış geri tarihli kayıt: A'nın ilk dönemine düşer (A'nın kendi dönemi) -> A'nın geçmişinde görünmemeli
        var backdated = IdOf(await Rec(Vet, b.HouseholdId, null, [Line(visit, 1m)], [animal.Id], description: "B-geri-tarihli", performedAt: t1.AddMinutes(5)));
        F.Clock.Advance(TimeSpan.FromHours(2));
        var rB = IdOf(await Rec(Vet, b.HouseholdId, null, [Line(visit, 1m), Line(drug, 3m)], [animal.Id], description: "B-dönemi-kayıt", performedAt: F.Clock.GetUtcNow().AddMinutes(-30)));
        F.Clock.Advance(TimeSpan.FromHours(1));
        await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/animals/{animal.Id}/owner", new { ownerHouseholdId = a.HouseholdId }));   // A dönemi 2
        F.Clock.Advance(TimeSpan.FromHours(2));
        var rA2 = IdOf(await Rec(Vet, a.HouseholdId, null, [Line(visit, 1m)], [animal.Id], description: "A2-kayıt", performedAt: F.Clock.GetUtcNow().AddMinutes(-30)));

        var view = await Ok(await As(a).GetAsync($"/api/vet/my/animals/{animal.Id}"));
        var ownIds = view.GetProperty("records").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([rA1, rA2], ownIds.OrderBy(i => i == rA1 ? 0 : 1)); // hanenin iki dönemi de records'ta
        var past = Assert.Single(view.GetProperty("previousHistory").EnumerateArray());    // yalnızca B dönemi, A'nın kendi dönemi tekrarlanmaz
        Assert.Equal("B-dönemi-kayıt", past.GetProperty("description").GetString());
        Assert.Equal(3m, Assert.Single(past.GetProperty("medicines").EnumerateArray()).GetProperty("quantity").GetDecimal());
        Assert.DoesNotContain("B-geri-tarihli", view.GetRawText());
        Assert.DoesNotContain("A1-kayıt", view.GetProperty("previousHistory").GetRawText());
        _ = (rB, backdated);
    }

    [DbFact]
    public async Task Previous_history_of_a_non_member_customer_period_hides_the_description()
    {
        var buyer = await Farmer();
        var cid = await Customer(Vet, "Gizli Müşteri");
        var drug = await Item(Vet, "İlaç " + Guid.NewGuid().ToString("N")[..5], "Medicine", "Package", 20m);
        var visit = await Visit(Vet, 100m);
        var animal = await Animal(Vet, customer: cid);
        F.Clock.Advance(TimeSpan.FromHours(2));
        await Rec(Vet, null, cid, [Line(visit, 1m), Line(drug, 2m)], [animal.Id], description: "müşteri-adı-geçen-açıklama", performedAt: F.Clock.GetUtcNow().AddMinutes(-30));
        F.Clock.Advance(TimeSpan.FromHours(1));
        await Ok(await As(Vet).PostAsJsonAsync($"/api/vet/animals/{animal.Id}/owner", new { ownerHouseholdId = buyer.HouseholdId }));
        var view = await Ok(await As(buyer).GetAsync($"/api/vet/my/animals/{animal.Id}"));
        var past = Assert.Single(view.GetProperty("previousHistory").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, past.GetProperty("description").ValueKind);
        Assert.Equal(2m, Assert.Single(past.GetProperty("medicines").EnumerateArray()).GetProperty("quantity").GetDecimal());
        Assert.DoesNotContain("müşteri-adı", view.GetRawText());
        Assert.DoesNotContain("Gizli Müşteri", view.GetRawText());
    }

    // ---- sahiplik notu yalnızca değişikliği yapan veterinerde ----
    [DbFact]
    public async Task Ownership_note_is_visible_only_to_the_vet_who_made_the_change()
    {
        var f1 = await Farmer(); var f2 = await Farmer();
        var animal = await Animal(Vet, f1.HouseholdId);
        await Ok(await As(Vet2).PostAsJsonAsync($"/api/vet/animals/{animal.Id}/owner", new { ownerHouseholdId = f2.HouseholdId, note = "vet2-sahiplik-notu" }));
        var mine = await Ok(await As(Vet2).GetAsync($"/api/vet/animals/{animal.Id}"));
        var other = await Ok(await As(Vet).GetAsync($"/api/vet/animals/{animal.Id}"));
        Assert.Contains("vet2-sahiplik-notu", mine.GetRawText());
        Assert.DoesNotContain("vet2-sahiplik-notu", other.GetRawText());
    }

    // ---- aynı requestId + farklı müşteri eşzamanlı ----
    [DbFact]
    public async Task Concurrent_same_request_id_with_different_customers_yields_client_id_conflict_not_500()
    {
        var f1 = await Farmer(); var f2 = await Farmer();
        var visit = await Visit(Vet, 100m);
        await Rec(Vet, f1.HouseholdId, null, [Line(visit, 1m)]);
        await Rec(Vet, f2.HouseholdId, null, [Line(visit, 1m)]);
        var rid = Guid.NewGuid();
        var pays = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => PostPayment(Vet, i % 2 == 0 ? f1.HouseholdId : f2.HouseholdId, null, 10m, rid)));
        Assert.Contains(pays, r => r.StatusCode == HttpStatusCode.OK);
        foreach (var r in pays.Where(r => r.StatusCode != HttpStatusCode.OK))
        {
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Equal("client_id_conflict", await ErrorCode(r));
        }
        Assert.Equal(1, await F.WithDb((db, _) => db.VetPayments.CountAsync(p => p.RequestId == rid)));

        var rrid = Guid.NewGuid();
        var recs = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => PostRecord(Vet, i % 2 == 0 ? f1.HouseholdId : f2.HouseholdId, null, [Line(visit, 1m)], requestId: rrid)));
        Assert.Contains(recs, r => r.StatusCode == HttpStatusCode.OK);
        foreach (var r in recs.Where(r => r.StatusCode != HttpStatusCode.OK))
            Assert.Equal("client_id_conflict", await ErrorCode(r));
        Assert.Equal(1, await F.WithDb((db, _) => db.VetRecords.CountAsync(x => x.RequestId == rrid)));
    }
}
