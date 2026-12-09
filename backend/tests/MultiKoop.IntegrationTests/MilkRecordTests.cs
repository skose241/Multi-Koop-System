using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Milk.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 3: süt kaydı, idempotency, toplu gönderim, cari yansıma, bildirim.</summary>
public sealed class MilkRecordTests : MilkTestBase
{
    [DbFact]
    public async Task Recording_writes_the_record_a_ledger_credit_with_the_price_snapshot_and_an_in_app_notification()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var measured = F.Clock.GetUtcNow().AddMinutes(-20);
        var res = await Ok(await Post(Collector, Rec(hh, Today, "Morning", 23.5m, measuredAt: measured)));
        var rec = res.GetProperty("record");
        Assert.False(res.GetProperty("alreadyExisted").GetBoolean());
        Assert.Equal(23.5m, rec.GetProperty("kg").GetDecimal());
        Assert.Equal(23.5m, rec.GetProperty("readKg").GetDecimal());
        Assert.Equal(JsonValueKind.Null, rec.GetProperty("correctedKg").ValueKind);
        Assert.True(rec.GetProperty("isOffRoute").GetBoolean()); // güzergah yok -> güzergah dışı
        Assert.Equal(measured.ToUnixTimeSeconds(), rec.GetProperty("measuredAt").GetDateTimeOffset().ToUnixTimeSeconds());

        var entry = Assert.Single(await LedgerOf(hh));
        Assert.Equal((LedgerDirection.Credit, LedgerCategory.MilkEarning, LedgerUnit.Kg), (entry.Direction, entry.Category, entry.Unit));
        Assert.Equal((23.5m, 20m, 470m), (entry.Quantity, entry.UnitPrice, entry.Amount));
        Assert.Equal((LedgerSources.Milk, rec.GetProperty("id").GetGuid(), 0), (entry.SourceModule, entry.SourceRecordId, entry.SourceRevision));
        Assert.Equal(Collector.UserId, entry.ActorUserId);
        Assert.Equal(hh, entry.OnBehalfOfHouseholdId);

        var n = Assert.Single(await MilkNotifications(farmer.UserId));
        Assert.Equal("Bugün sabah 23,5 kg süt kaydedildi.", n.Body);
        Assert.Equal(470m, await Balance(hh));
    }

    [DbFact]
    public async Task Sms_preferring_households_get_the_app_notification_but_no_sms()
    {
        var farmer = await Farmer();
        await F.WithDb(async (db, _) => { (await db.Households.SingleAsync(h => h.Id == farmer.HouseholdId)).NotificationChannel = NotificationChannel.Sms; await db.SaveChangesAsync(); });
        var smsBefore = await F.WithDb((db, _) => db.SmsOutbox.CountAsync());
        await Record(Collector, farmer.HouseholdId!.Value, Today);
        await F.RunJobs();
        Assert.Single(await MilkNotifications(farmer.UserId));
        Assert.Equal(smsBefore, await F.WithDb((db, _) => db.SmsOutbox.CountAsync()));
        Assert.DoesNotContain(F.Sms.Messages, m => m.Text.Contains("süt", StringComparison.OrdinalIgnoreCase));
    }

    [DbFact]
    public async Task Same_client_id_and_same_data_is_idempotent()
    {
        var farmer = await Farmer();
        var id = Guid.NewGuid();
        var first = await Ok(await Post(Collector, Rec(farmer.HouseholdId!.Value, Today, "Morning", 20m, id)));
        var again = await Ok(await Post(Collector2, Rec(farmer.HouseholdId!.Value, Today, "Morning", 20m, id))); // hatta başka toplayıcıdan yeniden deneme
        Assert.False(first.GetProperty("alreadyExisted").GetBoolean());
        Assert.True(again.GetProperty("alreadyExisted").GetBoolean());
        Assert.Equal(first.GetProperty("record").GetProperty("id").GetGuid(), again.GetProperty("record").GetProperty("id").GetGuid());
        // başka toplayıcının kaydına denk gelen tekrarda toplayıcı adı sızmaz; kaydı giren kendi tekrarında adı görür
        Assert.NotEqual(JsonValueKind.Null, first.GetProperty("record").GetProperty("collectorName").ValueKind);
        Assert.Equal(JsonValueKind.Null, again.GetProperty("record").GetProperty("collectorName").ValueKind);
        var mine = await Ok(await Post(Collector, Rec(farmer.HouseholdId!.Value, Today, "Morning", 20m, id)));
        Assert.NotEqual(JsonValueKind.Null, mine.GetProperty("record").GetProperty("collectorName").ValueKind);
        Assert.Single(await LedgerOf(farmer.HouseholdId!.Value));
        Assert.Single(await MilkNotifications(farmer.UserId));
        Assert.Equal(1, await F.WithDb((db, _) => db.MilkRecords.CountAsync(r => r.ClientId == id)));
    }

    [DbFact]
    public async Task Same_client_id_with_different_data_is_409()
    {
        var farmer = await Farmer();
        var id = Guid.NewGuid();
        await Ok(await Post(Collector, Rec(farmer.HouseholdId!.Value, Today, "Morning", 20m, id)));
        var r = await Post(Collector, Rec(farmer.HouseholdId!.Value, Today, "Morning", 21m, id));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var body = await Body(r);
        Assert.Equal(ApiErrorCodes.ClientIdReused, body.GetProperty("code").GetString());
        Assert.Equal(20m, body.GetProperty("existingRecord").GetProperty("kg").GetDecimal());
        var r2 = await Post(Collector, Rec(farmer.HouseholdId!.Value, Today, "Evening", 20m, id)); // başka sağım
        Assert.Equal(ApiErrorCodes.ClientIdReused, await ErrorCode(r2));
        Assert.Single(await LedgerOf(farmer.HouseholdId!.Value));
    }

    [DbFact]
    public async Task A_different_client_id_for_the_same_household_day_and_session_is_409_with_the_existing_record()
    {
        var farmer = await Farmer();
        var first = await Record(Collector, farmer.HouseholdId!.Value, Today, "Evening", 18m);
        var r = await Post(Collector2, Rec(farmer.HouseholdId!.Value, Today, "Evening", 19m));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var body = await Body(r);
        Assert.Equal(ApiErrorCodes.MilkRecordExists, body.GetProperty("code").GetString());
        var existing = body.GetProperty("existingRecord");
        Assert.Equal(first.GetProperty("id").GetGuid(), existing.GetProperty("id").GetGuid());
        Assert.Equal(18m, existing.GetProperty("kg").GetDecimal());
        Assert.False(existing.GetProperty("recordedByMe").GetBoolean());
        // sabah ve ertesi gün serbest; tek kayıt kuralı yalnızca aynı hücre için
        await Ok(await Post(Collector2, Rec(farmer.HouseholdId!.Value, Today, "Morning", 19m)));
        Assert.Equal(2, await F.WithDb((db, _) => db.MilkRecords.CountAsync(r => r.HouseholdId == farmer.HouseholdId)));
        Assert.Equal(2, (await LedgerOf(farmer.HouseholdId!.Value)).Count);
    }

    [DbFact]
    public async Task Quantity_date_and_measurement_time_are_validated()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        foreach (var kg in new[] { 0m, -5m, 2000.001m, 12.3456m, 5000m })
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(Collector, Rec(hh, Today, "Morning", kg))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(Collector, Rec(hh, Today.AddDays(1)))).StatusCode);                   // gelecek tarih
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(Collector, Rec(hh, Today, measuredAt: F.Clock.GetUtcNow().AddHours(2)))).StatusCode); // gelecek ölçüm zamanı
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(Collector, Rec(hh, Today, source: "Device"))).StatusCode);            // cihaz kaynağı okuma kimliği ister
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(Collector, Rec(hh, Today, "Noon"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(Collector, Rec(Guid.Empty, Today))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(Collector, Rec(Guid.NewGuid(), Today))).StatusCode);
        await Ok(await Post(Collector, Rec(hh, Today, "Morning", 2000m)));   // tam sınır geçerli
        await Ok(await Post(Collector, Rec(hh, Today, "Evening", 0.001m)));  // 0,001 x 20 = 0,02 TL
        Assert.Equal(2, (await LedgerOf(hh)).Count);
    }

    [DbFact]
    public async Task A_quantity_whose_amount_rounds_to_zero_is_rejected()
    {
        await SetMilkPrice(1m); // 0,001 kg x 1 TL = 0,001 -> 0,00
        var farmer = await Farmer();
        var r = await Post(Collector, Rec(farmer.HouseholdId!.Value, Today, "Morning", 0.001m));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(0, await F.WithDb((db, _) => db.MilkRecords.CountAsync(x => x.HouseholdId == farmer.HouseholdId)));
    }

    [DbFact]
    public async Task The_kg_limit_is_configurable()
    {
        await using var small = new ApiFactory(new Dictionary<string, string?> { ["Milk:MaxKgPerSession"] = "50" });
        small.CreateClient();
        var farmer = await small.CreateUser([], withHousehold: true);
        var col = await small.CreateUser(["milk-collector"]);
        var r = await small.ClientFor(col.UserId).PostAsJsonAsync("/api/milk/records", Rec(farmer.HouseholdId!.Value, TurkeyTime.ToLocalDate(small.Clock.GetUtcNow()), "Morning", 60m));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [DbFact]
    public async Task Recording_without_a_milk_price_is_rejected_and_nothing_is_saved()
    {
        await SetMilkPrice(null);
        var farmer = await Farmer();
        var r = await Post(Collector, Rec(farmer.HouseholdId!.Value, Today));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(ApiErrorCodes.PriceNotDefined, await ErrorCode(r));
        Assert.Equal(0, await F.WithDb((db, _) => db.MilkRecords.CountAsync(x => x.HouseholdId == farmer.HouseholdId)));
        Assert.Empty(await LedgerOf(farmer.HouseholdId!.Value));
        await SetMilkPrice(22m); // fiyat girilince aynı kayıt kabul edilir
        await Ok(await Post(Collector, Rec(farmer.HouseholdId!.Value, Today)));
        Assert.Equal(517m, (await LedgerOf(farmer.HouseholdId!.Value)).Single().Amount); // 23,5 x 22
    }

    [DbFact]
    public async Task Old_dates_in_a_closed_period_are_rejected_with_period_closed()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        await Record(Collector, hh, Today);
        var p1 = (await Periods()).Single();
        var draft = await Prepare(p1.Id);
        AdvancePast(p1);
        await Ok(await Approve(p1.Id, draft.GetProperty("revision").GetInt32()));

        var r = await Post(Collector, Rec(hh, p1.EndDate, "Evening"));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(ApiErrorCodes.PeriodClosed, await ErrorCode(r));
        Assert.Equal(1, await F.WithDb((db, _) => db.MilkRecords.CountAsync(x => x.HouseholdId == hh)));
        // ilk dönemden de önceki tarih: kayıt girilemez
        // (toplayıcıyı geriye dönük sınır durdurur; sınırdan muaf muhasebe için dönem kuralı devreye girer)
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(Collector, Rec(hh, p1.StartDate.AddDays(-5)))).StatusCode);
        var tooOld = await Post(Muh, Rec(hh, p1.StartDate.AddDays(-5)));
        Assert.True(tooOld.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict);
    }

    [DbFact]
    public async Task Inactive_households_cannot_receive_records()
    {
        var farmer = await Farmer();
        await F.WithDb(async (db, _) => { (await db.Households.SingleAsync(h => h.Id == farmer.HouseholdId)).Status = HouseholdStatus.Inactive; await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.Conflict, (await Post(Collector, Rec(farmer.HouseholdId!.Value, Today))).StatusCode);
    }

    [DbFact]
    public async Task Device_readings_come_from_the_mock_source_and_the_record_remembers_the_source()
    {
        var farmer = await Farmer();
        var reading = await Ok(await As(Collector).GetAsync($"/api/milk/device-reading?householdId={farmer.HouseholdId}&session=Morning"));
        Assert.Equal(31.5m, reading.GetProperty("kg").GetDecimal()); // deterministik sahte cihaz
        var readingId = reading.GetProperty("readingId").GetString()!;
        var rec = (await Ok(await Post(Collector, Rec(farmer.HouseholdId!.Value, Today, "Morning", reading.GetProperty("kg").GetDecimal(), source: "Device", deviceReadingId: readingId)))).GetProperty("record");
        Assert.Equal("Device", rec.GetProperty("source").GetString());
        Assert.Equal(readingId, await F.WithDb((db, _) => db.MilkRecords.Where(r => r.Id == rec.GetProperty("id").GetGuid()).Select(r => r.DeviceReadingId).SingleAsync()));
        Assert.Equal(HttpStatusCode.Forbidden, (await As(farmer).GetAsync($"/api/milk/device-reading?householdId={farmer.HouseholdId}&session=Morning")).StatusCode);
    }

    // ---- Toplu (offline) gönderim ----

    private async Task<JsonElement> Batch(ApiFactory.TestUser who, params object[] items) =>
        await Ok(await As(who).PostAsJsonAsync("/api/milk/records/batch", new { items }));

    [DbFact]
    public async Task Batch_returns_a_separate_result_per_item_and_one_bad_item_does_not_drop_the_others()
    {
        var a = await Farmer(); var b = await Farmer(); var c = await Farmer();
        var existingId = Guid.NewGuid();
        await Ok(await Post(Collector, Rec(a.HouseholdId!.Value, Today, "Morning", 10m, existingId)));
        var dupCell = Rec(a.HouseholdId!.Value, Today, "Morning", 11m);   // hücre dolu -> Conflict
        var idemp = Rec(a.HouseholdId!.Value, Today, "Morning", 10m, existingId); // aynı UUID + veri -> AlreadyExisted
        var ok1 = Rec(b.HouseholdId!.Value, Today, "Morning", 12.5m);
        var future = Rec(b.HouseholdId!.Value, Today.AddDays(2), "Morning", 5m);       // Error
        var huge = Rec(b.HouseholdId!.Value, Today, "Evening", 9999m);                 // Error
        var unknown = Rec(Guid.NewGuid(), Today, "Morning", 5m);                       // Error not_found
        var ok2 = Rec(c.HouseholdId!.Value, Today, "Evening", 8m);
        var reused = Rec(c.HouseholdId!.Value, Today, "Morning", 3m, existingId);      // UUID başka veriyle -> Conflict
        var res = await Batch(Collector, dupCell, idemp, ok1, future, huge, unknown, ok2, reused);

        var outcomes = res.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("outcome").GetString()).ToList();
        Assert.Equal(["Conflict", "AlreadyExisted", "Created", "Error", "Error", "Error", "Created", "Conflict"], outcomes);
        Assert.Equal((2, 1, 2, 3), (res.GetProperty("created").GetInt32(), res.GetProperty("alreadyExisted").GetInt32(), res.GetProperty("conflicts").GetInt32(), res.GetProperty("errors").GetInt32()));
        var results = res.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal(ApiErrorCodes.MilkRecordExists, results[0].GetProperty("errorCode").GetString());
        Assert.Equal(10m, results[0].GetProperty("existingRecord").GetProperty("kg").GetDecimal());
        Assert.Equal(ApiErrorCodes.ClientIdReused, results[7].GetProperty("errorCode").GetString());
        Assert.Equal(ApiErrorCodes.NotFound, results[5].GetProperty("errorCode").GetString());
        Assert.All(results.Select(r => r.GetProperty("clientId").GetGuid()), id => Assert.NotEqual(Guid.Empty, id));

        // yalnızca iyi kayıtlar yazıldı: önceki 1 + 2 yeni; cari kayıtlar tutarlı
        Assert.Equal(3, await F.WithDb((db, _) => db.MilkRecords.CountAsync()));
        Assert.Equal(3, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(e => e.Category == LedgerCategory.MilkEarning)));
        Assert.Equal(250m, await Balance(b.HouseholdId!.Value)); // 12,5 x 20
        Assert.Equal(160m, await Balance(c.HouseholdId!.Value));
        // audit: tek toplu komut kaydı, yalnızca başarılı kayıtların değişiklikleri
        var audit = await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(x => x.Operation == "RecordMilkBatchCommand" && x.ActorUserId == Collector.UserId).SingleAsync());
        Assert.True(audit.Success);
        Assert.Equal(Collector.UserId, audit.ActorUserId);
        Assert.Equal(2, JsonDocument.Parse(audit.Changes).RootElement.EnumerateArray().Count(x => x.GetProperty("entity").GetString() == "MilkRecord"));
        Assert.Contains("2 yeni", audit.Details);
    }

    [DbFact]
    public async Task Batch_is_idempotent_when_resent_and_combines_notifications_per_household()
    {
        var a = await Farmer(); var b = await Farmer();
        var items = new[]
        {
            Rec(a.HouseholdId!.Value, Today.AddDays(-1), "Morning", 10m), Rec(a.HouseholdId!.Value, Today.AddDays(-1), "Evening", 11m),
            Rec(a.HouseholdId!.Value, Today, "Morning", 12m), Rec(b.HouseholdId!.Value, Today, "Morning", 7.25m),
        };
        var first = await Batch(Collector, items);
        Assert.Equal(4, first.GetProperty("created").GetInt32());
        // bildirim seli yok: hane başına TEK bildirim (a: 3 kayıt birleşik, b: tek kayıt normal metin)
        var na = Assert.Single(await MilkNotifications(a.UserId));
        Assert.Contains("3 süt kaydı", na.Body);
        Assert.Contains("33,0", na.Body);
        Assert.Equal("Bugün sabah 7,25 kg süt kaydedildi.", Assert.Single(await MilkNotifications(b.UserId)).Body);

        var second = await Batch(Collector, items); // bağlantı koptu, aynı paket yeniden
        Assert.Equal((0, 4, 0, 0), (second.GetProperty("created").GetInt32(), second.GetProperty("alreadyExisted").GetInt32(), second.GetProperty("conflicts").GetInt32(), second.GetProperty("errors").GetInt32()));
        Assert.Equal(4, await F.WithDb((db, _) => db.MilkRecords.CountAsync()));
        Assert.Equal(4, (await LedgerOf(a.HouseholdId!.Value)).Count + (await LedgerOf(b.HouseholdId!.Value)).Count);
        Assert.Single(await MilkNotifications(a.UserId));
    }

    [DbFact]
    public async Task Batch_with_an_item_in_a_closed_period_still_saves_the_rest()
    {
        var a = await Farmer(); var b = await Farmer();
        await Record(Collector, a.HouseholdId!.Value, Today);
        var p1 = (await Periods()).Single();
        var draft = await Prepare(p1.Id);
        AdvancePast(p1);
        await Ok(await Approve(p1.Id, draft.GetProperty("revision").GetInt32()));
        var res = await Batch(Collector, Rec(b.HouseholdId!.Value, p1.EndDate, "Morning", 5m), Rec(b.HouseholdId!.Value, Today, "Morning", 6m));
        var results = res.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal("Error", results[0].GetProperty("outcome").GetString());
        Assert.Equal(ApiErrorCodes.PeriodClosed, results[0].GetProperty("errorCode").GetString());
        Assert.Equal("Created", results[1].GetProperty("outcome").GetString());
    }

    [DbFact]
    public async Task Batch_size_is_limited_and_empty_batches_are_rejected()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Collector).PostAsJsonAsync("/api/milk/records/batch", new { items = Array.Empty<object>() })).StatusCode);
        var many = Enumerable.Range(0, 201).Select(_ => Rec(Guid.NewGuid(), Today)).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Collector).PostAsJsonAsync("/api/milk/records/batch", new { items = many })).StatusCode);
    }

    [DbFact]
    public async Task Idempotent_batch_repeat_hides_another_collectors_name()
    {
        var farmer = await Farmer();
        var id = Guid.NewGuid();
        await Ok(await Post(Collector, Rec(farmer.HouseholdId!.Value, Today, "Morning", 12m, id)));
        var res = await Batch(Collector2, Rec(farmer.HouseholdId!.Value, Today, "Morning", 12m, id));
        var item = res.GetProperty("results")[0];
        Assert.Equal("AlreadyExisted", item.GetProperty("outcome").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("record").GetProperty("collectorName").ValueKind);
    }

    [DbFact]
    public async Task Collector_may_backdate_two_days_but_not_three_and_accounting_may_enter_older_records()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        Assert.Equal(HttpStatusCode.OK, (await Post(Collector, Rec(hh, Today.AddDays(-2), "Morning"))).StatusCode); // sınır günü dahil
        var tooOld = await Post(Collector, Rec(hh, Today.AddDays(-3), "Morning"));
        Assert.Equal(HttpStatusCode.Forbidden, tooOld.StatusCode);
        Assert.Equal(ApiErrorCodes.MilkBackdateLimit, (await Body(tooOld)).GetProperty("code").GetString());
        Assert.Equal(1, await F.WithDb((db, _) => db.MilkRecords.CountAsync()));

        // toplu gönderim: öğe bazında ayrı hata, diğerleri kaydedilir
        var res = await Batch(Collector, Rec(hh, Today.AddDays(-3), "Evening"), Rec(hh, Today.AddDays(-1), "Evening"), Rec(hh, Today.AddDays(-30), "Morning"));
        var results = res.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal(["Error", "Created", "Error"], results.Select(r => r.GetProperty("outcome").GetString()));
        Assert.Equal(ApiErrorCodes.MilkBackdateLimit, results[0].GetProperty("errorCode").GetString());
        Assert.Equal(ApiErrorCodes.MilkBackdateLimit, results[2].GetProperty("errorCode").GetString());
        Assert.Equal(2, await F.WithDb((db, _) => db.MilkRecords.CountAsync()));

        // muhasebe (CorrectAny) daha eski tarihli kaydı girebilir
        Assert.Equal(HttpStatusCode.OK, (await Post(Muh, Rec(hh, Today.AddDays(-3), "Morning"))).StatusCode);
        Assert.Equal(3, await F.WithDb((db, _) => db.MilkRecords.CountAsync()));
        // kasiyer, SS, YK ve çiftçi hâlâ kayıt giremez
        foreach (var who in new[] { Cashier, Ss, Board, farmer })
            Assert.Equal(HttpStatusCode.Forbidden, (await Post(who, Rec(hh, Today, "Evening"))).StatusCode);
    }

    [DbFact]
    public async Task Idempotent_repeat_of_a_backdated_record_still_returns_already_existed_after_the_limit_has_passed()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var id = Guid.NewGuid(); var idBatch = Guid.NewGuid();
        var first = await Ok(await Post(Collector, Rec(hh, Today.AddDays(-2), "Morning", 11m, id)));
        await Ok(await Post(Collector, Rec(hh, Today.AddDays(-2), "Evening", 12m, idBatch)));
        NextTurkeyDay(); // bugün-2 tarihli kayıt artık bugün-3: yeni kayıt reddedilir ama tekrar reddedilmez

        var again = await Ok(await Post(Collector, Rec(hh, Today.AddDays(-3), "Morning", 11m, id)));
        Assert.True(again.GetProperty("alreadyExisted").GetBoolean());
        Assert.Equal(first.GetProperty("record").GetProperty("id").GetGuid(), again.GetProperty("record").GetProperty("id").GetGuid());
        var batch = await Batch(Collector, Rec(hh, Today.AddDays(-3), "Evening", 12m, idBatch));
        Assert.Equal("AlreadyExisted", batch.GetProperty("results")[0].GetProperty("outcome").GetString());
        // aynı eski tarihe YENİ bir UUID ile kayıt hâlâ reddedilir
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(Collector, Rec(hh, Today.AddDays(-3), "Morning", 11m))).StatusCode);
        Assert.Equal(2, await F.WithDb((db, _) => db.MilkRecords.CountAsync()));
    }

    [DbFact]
    public async Task Records_entered_by_accounting_are_not_marked_off_route_but_a_collectors_are()
    {
        var farmer = await Farmer();
        var hh = farmer.HouseholdId!.Value;
        var byCollector = await Record(Collector, hh, Today, "Morning");
        Assert.True(byCollector.GetProperty("isOffRoute").GetBoolean()); // güzergah tanımsız -> toplayıcı için güzergah dışı
        var byAccounting = (await Ok(await Post(Muh, Rec(hh, Today, "Evening")))).GetProperty("record");
        Assert.False(byAccounting.GetProperty("isOffRoute").GetBoolean());
        Assert.False(string.IsNullOrEmpty(byAccounting.GetProperty("collectorName").GetString())); // giren kişi görünür
        var detail = await Ok(await As(Muh).GetAsync($"/api/milk/records/{byAccounting.GetProperty("id").GetGuid()}"));
        Assert.False(detail.GetProperty("record").GetProperty("isOffRoute").GetBoolean());
        Assert.False(string.IsNullOrEmpty(detail.GetProperty("record").GetProperty("collectorName").GetString()));
    }

    [DbFact]
    public async Task Batch_with_a_null_element_is_a_400_not_a_500()
    {
        var farmer = await Farmer();
        var good = JsonSerializer.Serialize(Rec(farmer.HouseholdId!.Value, Today));
        var resp = await As(Collector).PostAsync("/api/milk/records/batch",
            new StringContent($"{{\"items\":[null,{good}]}}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal(0, await F.WithDb((db, _) => db.MilkRecords.CountAsync()));
    }

    [DbFact]
    public async Task Batch_audit_row_carries_the_household_for_single_household_batches_and_a_count_for_multi_household_ones()
    {
        var a = await Farmer(); var b = await Farmer();
        await Batch(Collector, Rec(a.HouseholdId!.Value, Today, "Morning"), Rec(a.HouseholdId!.Value, Today, "Evening"));
        await Batch(Collector, Rec(a.HouseholdId!.Value, Today.AddDays(-1), "Morning"), Rec(b.HouseholdId!.Value, Today.AddDays(-1), "Morning"));
        var logs = await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(x => x.Operation == "RecordMilkBatchCommand" && x.ActorUserId == Collector.UserId).OrderBy(x => x.OccurredAt).ToListAsync());
        Assert.Equal(2, logs.Count);
        Assert.Equal(a.HouseholdId, logs[0].OnBehalfOfHouseholdId);
        Assert.Null(logs[1].OnBehalfOfHouseholdId);
        Assert.Contains("2 hane", logs[1].Details);
    }

    [DbFact]
    public async Task Recording_sets_audit_actor_and_household_separately()
    {
        var farmer = await Farmer();
        await Record(Collector, farmer.HouseholdId!.Value, Today);
        var audit = await F.WithDb((db, _) => db.AuditLogs.AsNoTracking().Where(x => x.Operation == "RecordMilkCommand" && x.ActorUserId == Collector.UserId).SingleAsync());
        Assert.Equal((Collector.UserId, farmer.HouseholdId), (audit.ActorUserId, audit.OnBehalfOfHouseholdId));
        Assert.True(audit.Success);
    }
}
