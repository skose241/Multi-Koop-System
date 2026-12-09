using System.Net;
using System.Text.Json;
using System.Net.Http.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.IntegrationTests;

public sealed class PricesIntegrationTests : LedgerTestBase
{
    private static string NewCode() => "t-" + Guid.NewGuid().ToString("N")[..10];

    private async Task<Guid> NewItem(string? code = null)
    {
        var r = await Ok(await As(Muh).PostAsJsonAsync("/api/prices/items", new { code = code ?? NewCode(), name = "Test kalemi", unit = "Bag", module = "Feed" }));
        return r.GetProperty("id").GetGuid();
    }

    private string Today() => TurkeyTime.ToLocalDate(F.Clock.GetUtcNow()).ToString("yyyy-MM-dd");

    private string Tomorrow() => TurkeyTime.ToLocalDate(F.Clock.GetUtcNow()).AddDays(1).ToString("yyyy-MM-dd");

    /// <summary>Test kurulumu: bugün (yürürlükte) geçerli sürüm API'den girilemediği için doğrudan eklenir (INSERT tetikleyiciye takılmaz).</summary>
    private Task<Guid> InsertEffective(Guid item, decimal price, int dayOffset = 0) => F.WithDb(async (db, _) =>
    {
        var v = new MultiKoop.Api.Modules.Prices.Domain.PriceVersion
        {
            Id = Guid.CreateVersion7(), PriceItemId = item, Price = price, CreatedAt = F.Clock.GetUtcNow(),
            ValidFrom = TurkeyTime.StartOfDay(TurkeyTime.ToLocalDate(F.Clock.GetUtcNow()).AddDays(dayOffset)),
        };
        db.PriceVersions.Add(v);
        await db.SaveChangesAsync();
        return v.Id;
    });

    private async Task<Guid> AddVersion(Guid item, decimal price, int dayOffset)
    {
        var day = TurkeyTime.ToLocalDate(F.Clock.GetUtcNow()).AddDays(dayOffset).ToString("yyyy-MM-dd");
        var r = await Ok(await As(Muh).PostAsJsonAsync($"/api/prices/items/{item}/versions", new { price, validFrom = day, note = "n" }));
        return r.GetProperty("id").GetGuid();
    }

    [DbFact]
    public async Task Prices_are_versioned_never_overwritten_and_history_is_ordered_for_the_chart()
    {
        var item = await NewItem();
        var today = TurkeyTime.ToLocalDate(F.Clock.GetUtcNow());
        await InsertEffective(item, 90m);
        foreach (var (price, day) in new[] { (100m, 1), (120.5m, 11), (110m, 6) })
            await AddVersion(item, price, day);

        var history = await Ok(await As(Muh).GetAsync($"/api/prices/items/{item}/history"));
        var prices = history.GetProperty("versions").EnumerateArray().Select(v => v.GetProperty("price").GetDecimal()).ToList();
        Assert.Equal([90m, 100m, 110m, 120.5m], prices); // eskiden yeniye (grafik)
        Assert.Equal(90m, history.GetProperty("item").GetProperty("currentPrice").GetDecimal());
        Assert.Equal(100m, history.GetProperty("item").GetProperty("nextPrice").GetDecimal());

        var at = Uri.EscapeDataString(TurkeyTime.StartOfDay(today.AddDays(7)).ToString("O"));
        Assert.Equal(110m, (await Ok(await As(Muh).GetAsync($"/api/prices/items/{item}/price-at?at={at}"))).GetProperty("price").GetDecimal());
        var before = Uri.EscapeDataString(TurkeyTime.StartOfDay(today.AddDays(-1)).ToString("O"));
        Assert.Equal(JsonValueKind.Null, (await Ok(await As(Muh).GetAsync($"/api/prices/items/{item}/price-at?at={before}"))).GetProperty("price").ValueKind);

        // DB: sürümler değiştirilemez/silinemez (fiyat geçmişine özel hata kodu MKP06)
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("UPDATE price_versions SET price = 1")));
        Assert.Equal("MKP06", Pg(ex)?.SqlState);
        Assert.Contains("Fiyat geçmişi", Pg(ex)!.MessageText);
        var ex2 = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("DELETE FROM price_versions")));
        Assert.Equal("MKP06", Pg(ex2)?.SqlState);
        var ex3 = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("TRUNCATE price_versions")));
        Assert.Equal("MKP06", Pg(ex3)?.SqlState);

        // aynı gün ikinci fiyat: 409; bugün ve geçmiş: 400 (en erken yarın); negatif ve fazla ondalık: 400
        Assert.Equal(HttpStatusCode.Conflict, (await As(Muh).PostAsJsonAsync($"/api/prices/items/{item}/versions", new { price = 1m, validFrom = Tomorrow() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync($"/api/prices/items/{item}/versions", new { price = 1m, validFrom = today.ToString("yyyy-MM-dd") })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync($"/api/prices/items/{item}/versions", new { price = 1m, validFrom = today.AddDays(-1).ToString("yyyy-MM-dd") })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync($"/api/prices/items/{item}/versions", new { price = -1m, validFrom = today.AddDays(30).ToString("yyyy-MM-dd") })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync($"/api/prices/items/{item}/versions", new { price = 1.23456m, validFrom = today.AddDays(30).ToString("yyyy-MM-dd") })).StatusCode);
    }

    [DbFact]
    public async Task First_price_of_an_item_may_start_today_but_later_prices_need_tomorrow_at_the_earliest()
    {
        var item = await NewItem();
        var today = TurkeyTime.ToLocalDate(F.Clock.GetUtcNow());
        // hiç fiyatı yok: dün olamaz, bugün olabilir
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync($"/api/prices/items/{item}/versions", new { price = 10m, validFrom = today.AddDays(-1).ToString("yyyy-MM-dd") })).StatusCode);
        var first = await AddVersion(item, 10m, 0);
        // artık fiyatı var: bugün için ikinci fiyat 400 (en erken yarın)
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync($"/api/prices/items/{item}/versions", new { price = 11m, validFrom = today.ToString("yyyy-MM-dd") })).StatusCode);
        await AddVersion(item, 12m, 1);

        // iptal edilmiş fiyat "fiyat var" sayılmaz: yalnızca iptal edilmiş sürümü olan kalem yine ilk fiyatı bugün alabilir
        var item2 = await NewItem();
        var future = await AddVersion(item2, 5m, 3);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync($"/api/prices/items/{item2}/versions", new { price = 6m, validFrom = today.ToString("yyyy-MM-dd") })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(Muh).PostAsJsonAsync($"/api/prices/versions/{future}/void", new { reason = "yanlış giriş" })).StatusCode);
        await AddVersion(item2, 6m, 0);
        Assert.NotEqual(Guid.Empty, first);
    }

    [DbFact]
    public async Task Everyone_authenticated_sees_prices_even_without_role_or_household_but_only_accounting_changes_them()
    {
        var item = await NewItem();
        var farmer = await Farmer();
        var bare = await F.CreateUser([]); // rolü de hanesi de yok
        foreach (var who in new[] { farmer, bare, Cashier, Ss, Board, Muh })
        {
            Assert.Equal(HttpStatusCode.OK, (await As(who).GetAsync("/api/prices/items")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await As(who).GetAsync($"/api/prices/items/{item}/history")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await As(who).GetAsync($"/api/prices/items/{item}/price-at")).StatusCode);
        }
        var body = new { price = 5m, validFrom = Tomorrow() };
        foreach (var who in new[] { farmer, bare, Cashier, Ss, Board })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).PostAsJsonAsync($"/api/prices/items/{item}/versions", body)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).PostAsJsonAsync("/api/prices/items", new { code = NewCode(), name = "x", unit = "Kg", module = "Milk" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).PostAsJsonAsync($"/api/prices/versions/{Guid.NewGuid()}/void", new { reason = "deneme" })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await F.CreateClient().GetAsync("/api/prices/items")).StatusCode);
    }

    [DbFact]
    public async Task A_not_yet_effective_version_can_be_voided_and_is_skipped_everywhere_and_the_day_can_be_reused()
    {
        var farmer = await Farmer();
        var item = await NewItem();
        await InsertEffective(item, 90m);
        var future = await AddVersion(item, 100m, 3);
        var farther = await AddVersion(item, 130m, 9);

        var voided = await Ok(await As(Muh).PostAsJsonAsync($"/api/prices/versions/{future}/void", new { reason = "Yanlış tutar girildi" }));
        Assert.Equal(future, voided.GetProperty("id").GetGuid());
        Assert.True(voided.GetProperty("notifiedUserCount").GetInt32() >= 2);

        // silinmedi, işaretlendi
        var row = await F.WithDb((db, _) => db.PriceVersions.AsNoTracking().SingleAsync(v => v.Id == future));
        Assert.NotNull(row.VoidedAt);
        Assert.Equal((Muh.UserId, "Yanlış tutar girildi"), (row.VoidedByUserId, row.VoidReason));

        // geçmiş/grafik, güncel-sonraki fiyat ve price-at iptal edileni görmez
        var history = await Ok(await As(farmer).GetAsync($"/api/prices/items/{item}/history"));
        Assert.Equal([90m, 130m], history.GetProperty("versions").EnumerateArray().Select(v => v.GetProperty("price").GetDecimal()).ToList());
        Assert.Equal(130m, history.GetProperty("item").GetProperty("nextPrice").GetDecimal());
        var at = Uri.EscapeDataString(TurkeyTime.StartOfDay(TurkeyTime.ToLocalDate(F.Clock.GetUtcNow()).AddDays(4)).ToString("O"));
        Assert.Equal(90m, (await Ok(await As(farmer).GetAsync($"/api/prices/items/{item}/price-at?at={at}"))).GetProperty("price").GetDecimal());
        var list = await Ok(await As(farmer).GetAsync("/api/prices/items"));
        Assert.Equal(130m, list.EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == item).GetProperty("nextPrice").GetDecimal());

        // iptal edilen günün yerine yeni sürüm girilebilir (kısmi tekillik)
        await AddVersion(item, 105m, 3);
        var history2 = await Ok(await As(farmer).GetAsync($"/api/prices/items/{item}/history"));
        Assert.Equal([90m, 105m, 130m], history2.GetProperty("versions").EnumerateArray().Select(v => v.GetProperty("price").GetDecimal()).ToList());

        // ikinci iptal 409; olmayan sürüm 404; gerekçe zorunlu 400
        Assert.Equal(HttpStatusCode.Conflict, (await As(Muh).PostAsJsonAsync($"/api/prices/versions/{future}/void", new { reason = "tekrar" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(Muh).PostAsJsonAsync($"/api/prices/versions/{Guid.NewGuid()}/void", new { reason = "yok" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync($"/api/prices/versions/{farther}/void", new { reason = "" })).StatusCode);

        // bildirim: herkese "fiyat değişikliği iptal edildi"
        var notes = await Ok(await As(farmer).GetAsync("/api/notifications?unreadOnly=true&pageSize=50"));
        var n = notes.GetProperty("items").EnumerateArray().First(x => x.GetProperty("type").GetString() == NotificationTypes.PriceChangeVoided);
        Assert.Contains("iptal edildi", n.GetProperty("title").GetString());
        Assert.DoesNotContain(farmer.Tc, n.GetProperty("body").GetString());

        // audit
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(a => a.Operation == "VoidPriceVersionCommand" && a.Success && a.ActorUserId == Muh.UserId)));
    }

    [DbFact]
    public async Task Voided_versions_are_returned_in_history_only_to_price_managers_with_reason_and_actor()
    {
        var farmer = await Farmer();
        var item = await NewItem();
        await InsertEffective(item, 90m);
        var future = await AddVersion(item, 100m, 3);
        await AddVersion(item, 130m, 9);
        await Ok(await As(Muh).PostAsJsonAsync($"/api/prices/versions/{future}/void", new { reason = "Yanlış tutar" }));

        var managed = await Ok(await As(Muh).GetAsync($"/api/prices/items/{item}/history"));
        var versions = managed.GetProperty("versions").EnumerateArray().ToList();
        Assert.Equal([90m, 100m, 130m], versions.Select(v => v.GetProperty("price").GetDecimal()).ToList());
        var voided = versions.Single(v => v.GetProperty("id").GetGuid() == future);
        Assert.Equal(System.Text.Json.JsonValueKind.String, voided.GetProperty("voidedAt").ValueKind);
        Assert.Equal("Yanlış tutar", voided.GetProperty("voidReason").GetString());
        Assert.False(string.IsNullOrWhiteSpace(voided.GetProperty("voidedByName").GetString()));
        Assert.All(versions.Where(v => v.GetProperty("id").GetGuid() != future), v => Assert.Equal(System.Text.Json.JsonValueKind.Null, v.GetProperty("voidedAt").ValueKind));
        // iptal edilen güncel/sonraki fiyat hesabına girmez
        Assert.Equal(130m, managed.GetProperty("item").GetProperty("nextPrice").GetDecimal());

        // diğer kullanıcılar (çiftçi, kasiyer, yönetim kurulu, sistem sahibi) iptal edilen sürümü hiç görmez
        foreach (var who in new[] { farmer, Cashier, Board, Ss })
        {
            var json = await Ok(await As(who).GetAsync($"/api/prices/items/{item}/history"));
            Assert.Equal([90m, 130m], json.GetProperty("versions").EnumerateArray().Select(v => v.GetProperty("price").GetDecimal()).ToList());
            Assert.DoesNotContain("Yanlış tutar", json.GetRawText());
        }
        var at = Uri.EscapeDataString(TurkeyTime.StartOfDay(TurkeyTime.ToLocalDate(F.Clock.GetUtcNow()).AddDays(4)).ToString("O"));
        Assert.Equal(90m, (await Ok(await As(Muh).GetAsync($"/api/prices/items/{item}/price-at?at={at}"))).GetProperty("price").GetDecimal());
    }

    [DbFact]
    public async Task An_effective_version_cannot_be_voided_and_the_trigger_only_allows_the_narrow_void_exception()
    {
        var item = await NewItem();
        var effective = await InsertEffective(item, 90m);
        var future = await AddVersion(item, 100m, 5);

        Assert.Equal(HttpStatusCode.Conflict, (await As(Muh).PostAsJsonAsync($"/api/prices/versions/{effective}/void", new { reason = "çok geç" })).StatusCode);

        // veritabanı: yürürlükteki satır için hiçbir alan (iptal dahil) değişmez
        var e1 = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("UPDATE price_versions SET voided_at = now() WHERE id = {0}", effective)));
        Assert.Equal("MKP06", Pg(e1)?.SqlState);
        // gelecekteki satırda iptal dışı alan değişmez, silinemez
        var e2 = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("UPDATE price_versions SET price = 1 WHERE id = {0}", future)));
        Assert.Equal("MKP06", Pg(e2)?.SqlState);
        var e3 = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("UPDATE price_versions SET voided_at = now(), price = 2 WHERE id = {0}", future)));
        Assert.Equal("MKP06", Pg(e3)?.SqlState);
        var e4 = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("DELETE FROM price_versions WHERE id = {0}", future)));
        Assert.Equal("MKP06", Pg(e4)?.SqlState);

        // yalnızca iptal alanları, yalnızca yürürlüğe girmemiş satırda: izinli; iptal edilen sonra tekrar değiştirilemez
        await F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("UPDATE price_versions SET voided_at = now(), void_reason = 'sql' WHERE id = {0}", future));
        var e5 = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync("UPDATE price_versions SET voided_at = NULL WHERE id = {0}", future)));
        Assert.Equal("MKP06", Pg(e5)?.SqlState);
    }

    [DbFact]
    public async Task Price_error_codes_map_to_http_errors()
    {
        // MKP06 -> price_history_immutable (409); ham SQL yolunda değil, uygulama yolunda: DbUpdateException eşlemesi
        var item = await NewItem();
        var version = await AddVersion(item, 7m, 2);
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb(async (db, _) =>
        {
            var v = await db.PriceVersions.SingleAsync(x => x.Id == version);
            v.Price = 8m;
            await db.SaveChangesAsync();
        }));
        var mapped = MultiKoop.Api.Common.Errors.DatabaseErrors.ToConflict(ex);
        Assert.NotNull(mapped);
        Assert.Equal((409, "price_history_immutable"), (mapped!.StatusCode, mapped.Code));
    }

    [DbFact]
    public async Task Price_change_notifies_active_users_in_app_without_personal_data()
    {
        var farmer = await Farmer();
        var item = await NewItem();
        var r = await Ok(await As(Muh).PostAsJsonAsync($"/api/prices/items/{item}/versions", new { price = 650.75m, validFrom = Tomorrow() }));
        Assert.True(r.GetProperty("notifiedUserCount").GetInt32() >= 2);

        var notes = await Ok(await As(farmer).GetAsync("/api/notifications?unreadOnly=true&pageSize=50"));
        var n = notes.GetProperty("items").EnumerateArray().First(x => x.GetProperty("type").GetString() == NotificationTypes.PriceChanged);
        var body = n.GetProperty("body").GetString()!;
        Assert.Contains("650,75", body);
        Assert.Contains("Test kalemi", body);
        Assert.DoesNotContain("Test Kişi", body);
        Assert.DoesNotContain(farmer.Tc, body);
        Assert.DoesNotContain(farmer.Phone, body);
    }

    [DbFact]
    public async Task Price_notification_shows_as_many_decimals_as_needed_not_rounded_to_two()
    {
        var farmer = await Farmer();
        var item = await NewItem();
        await Ok(await As(Muh).PostAsJsonAsync($"/api/prices/items/{item}/versions", new { price = 1.2345m, validFrom = Tomorrow() }));
        var item2 = await NewItem();
        await Ok(await As(Muh).PostAsJsonAsync($"/api/prices/items/{item2}/versions", new { price = 1200m, validFrom = Tomorrow() }));
        var notes = await Ok(await As(farmer).GetAsync("/api/notifications?unreadOnly=true&pageSize=50"));
        var bodies = notes.GetProperty("items").EnumerateArray().Where(x => x.GetProperty("type").GetString() == NotificationTypes.PriceChanged)
            .Select(x => x.GetProperty("body").GetString()!).ToList();
        Assert.Contains(bodies, b => b.Contains("1,2345 TL"));
        Assert.Contains(bodies, b => b.Contains("1.200,00 TL"));
    }

    [DbFact]
    public async Task Price_changes_are_audited_with_actor()
    {
        var item = await NewItem();
        await Ok(await As(Muh).PostAsJsonAsync($"/api/prices/items/{item}/versions", new { price = 9m, validFrom = Tomorrow() }));
        Assert.True(await F.WithDb((db, _) => db.AuditLogs.AnyAsync(a => a.Operation == "SetPriceCommand" && a.Success && a.ActorUserId == Muh.UserId)));
    }
    [DbFact]
    public async Task Item_codes_are_unique_validated_and_the_milk_item_exists()
    {
        var code = NewCode();
        await NewItem(code);
        Assert.Equal(HttpStatusCode.Conflict, (await As(Muh).PostAsJsonAsync("/api/prices/items", new { code, name = "x", unit = "Kg", module = "Milk" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync("/api/prices/items", new { code = "Bad Code", name = "x", unit = "Kg", module = "Milk" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsJsonAsync("/api/prices/items", new { code = NewCode(), name = "x", unit = "Kg", module = "Vet" })).StatusCode);
        var items = await Ok(await As(Muh).GetAsync("/api/prices/items"));
        var milk = items.EnumerateArray().Single(i => i.GetProperty("code").GetString() == "milk");
        Assert.Equal("Kg", milk.GetProperty("unit").GetString());
    }

}

public sealed class OpeningBalanceIntegrationTests : LedgerTestBase
{
    private static byte[] Workbook(params (string MemberNo, object? Amount)[] rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Ciftci_Uye_Listesi");
        ws.Cell(1, 1).Value = "Üye Kodu"; ws.Cell(1, 2).Value = "Adı Soyadı"; ws.Cell(1, 3).Value = "Önceki Dönem Devir Borcu";
        for (var i = 0; i < rows.Length; i++)
        {
            ws.Cell(i + 2, 1).Value = rows[i].MemberNo;
            ws.Cell(i + 2, 2).Value = "Ad Soyad";
            switch (rows[i].Amount)
            {
                case decimal d: ws.Cell(i + 2, 3).Value = d; break;
                case string s: ws.Cell(i + 2, 3).Value = s; break;
            }
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static MultipartFormDataContent Upload(byte[] bytes, string name = "acilis.xlsx")
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", name);
        content.Add(new StringContent(MultiKoop.Api.Common.Excel.ImportFileHash.Compute(bytes)), "expectedSha256"); // önizlemedeki özet (uygulamada zorunlu)
        return content;
    }

    private async Task<string> MemberNo(ApiFactory.TestUser u) =>
        await F.WithDb((db, _) => db.Households.Where(h => h.Id == u.HouseholdId).Select(h => h.MemberNo).SingleAsync());

    [DbFact]
    public async Task Preview_does_not_write_and_apply_writes_debits_and_credits_into_the_current_period()
    {
        var a = await Farmer(); var b = await Farmer(); var c = await Farmer();
        var rows = new (string, object?)[] { (await MemberNo(a), 1500.50m), (await MemberNo(b), "-200,25"), (await MemberNo(c), 0m) };

        var preview = await Ok(await As(Muh).PostAsync("/api/ledger/opening-balances/import/preview", Upload(Workbook(rows))));
        Assert.Equal((2, 1, 0, true), (preview.GetProperty("addCount").GetInt32(), preview.GetProperty("skipCount").GetInt32(), preview.GetProperty("errorCount").GetInt32(), preview.GetProperty("canApply").GetBoolean()));
        Assert.Equal(1500.50m, preview.GetProperty("totalDebit").GetDecimal());
        Assert.Equal(200.25m, preview.GetProperty("totalCredit").GetDecimal());
        Assert.Equal(0, await F.WithDb((db, _) => db.LedgerEntries.CountAsync()));

        var result = await Ok(await As(Muh).PostAsync("/api/ledger/opening-balances/import/apply", Upload(Workbook(rows))));
        Assert.Equal(2, result.GetProperty("addedCount").GetInt32());
        Assert.Equal(-1500.50m, await Balance(a.HouseholdId!.Value)); // borç
        Assert.Equal(200.25m, await Balance(b.HouseholdId!.Value));   // alacak
        var e = await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().SingleAsync(x => x.HouseholdId == a.HouseholdId));
        Assert.Equal((LedgerCategory.OpeningBalance, LedgerDirection.Debit, LedgerSources.OpeningBalance, Muh.UserId), (e.Category, e.Direction, e.SourceModule, e.ActorUserId));
        Assert.Equal(1, await F.WithDb((db, _) => db.AuditLogs.CountAsync(x => x.Operation == "ApplyOpeningBalanceImportCommand" && x.Success && x.ActorUserId == Muh.UserId)));
    }

    [DbFact]
    public async Task Repeat_import_for_the_same_household_is_blocked_until_the_earlier_entry_is_reversed()
    {
        var a = await Farmer();
        var no = await MemberNo(a);
        await Ok(await As(Muh).PostAsync("/api/ledger/opening-balances/import/apply", Upload(Workbook((no, 100m)))));

        var again = await As(Muh).PostAsync("/api/ledger/opening-balances/import/apply", Upload(Workbook((no, 100m))));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        var preview = await Ok(await As(Muh).PostAsync("/api/ledger/opening-balances/import/preview", Upload(Workbook((no, 100m)))));
        Assert.False(preview.GetProperty("canApply").GetBoolean());
        Assert.Contains("zaten aktarılmış", preview.GetProperty("rows")[0].GetProperty("errors")[0].GetString());
        Assert.Equal(1, await F.WithDb((db, _) => db.LedgerEntries.CountAsync(x => x.Category == LedgerCategory.OpeningBalance)));

        var entry = await F.WithDb((db, _) => db.LedgerEntries.AsNoTracking().SingleAsync(x => x.Category == LedgerCategory.OpeningBalance));
        await Ok(await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{entry.Id}/reverse", new { reason = "Hatalı dosya" }));
        await Ok(await As(Muh).PostAsync("/api/ledger/opening-balances/import/apply", Upload(Workbook((no, 80m)))));
        Assert.Equal(-80m, await Balance(a.HouseholdId!.Value));
    }

    [DbFact]
    public async Task Import_is_all_or_nothing_and_reports_row_errors()
    {
        var a = await Farmer();
        var rows = new (string, object?)[] { (await MemberNo(a), 50m), ("YOK-123", 10m), (await MemberNo(a), 5m) };
        var preview = await Ok(await As(Muh).PostAsync("/api/ledger/opening-balances/import/preview", Upload(Workbook(rows))));
        Assert.True(preview.GetProperty("errorCount").GetInt32() >= 2);
        Assert.False(preview.GetProperty("canApply").GetBoolean());
        var apply = await As(Muh).PostAsync("/api/ledger/opening-balances/import/apply", Upload(Workbook(rows)));
        Assert.Equal(HttpStatusCode.BadRequest, apply.StatusCode);
        Assert.Equal(0, await F.WithDb((db, _) => db.LedgerEntries.CountAsync()));
        // bozuk dosya / yanlış uzantı
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsync("/api/ledger/opening-balances/import/preview", Upload([1, 2, 3, 4], "x.xlsx"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsync("/api/ledger/opening-balances/import/preview", Upload(Workbook(rows), "x.csv"))).StatusCode);
    }

    [DbFact]
    public async Task Only_accounting_can_import_opening_balances()
    {
        var a = await Farmer();
        var bytes = Workbook((await MemberNo(a), 10m));
        foreach (var who in new[] { a, Board, Ss, Cashier })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).PostAsync("/api/ledger/opening-balances/import/preview", Upload(bytes))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await As(who).PostAsync("/api/ledger/opening-balances/import/apply", Upload(bytes))).StatusCode);
        }
        Assert.Equal(0, await F.WithDb((db, _) => db.LedgerEntries.CountAsync()));
    }

    [DbFact]
    public async Task Opening_balances_flow_into_the_first_settlement_as_carry_in()
    {
        var a = await Farmer();
        await Ok(await As(Muh).PostAsync("/api/ledger/opening-balances/import/apply", Upload(Workbook((await MemberNo(a), 1000m)))));
        await Milk(a.HouseholdId!.Value, 300m, 10m); // +3000
        var p1 = (await Periods()).Single();
        var draft = await Prepare(p1.Id);
        Assert.Equal(2000m, draft.GetProperty("totals").GetProperty("closingBalance").GetDecimal()); // -1000 devir + 3000
        var line = (await Ok(await As(Muh).GetAsync($"/api/settlement/periods/{p1.Id}/settlement"))).GetProperty("lines").GetProperty("items")[0];
        Assert.Equal(-1000m, line.GetProperty("carryIn").GetDecimal());
    }
}
