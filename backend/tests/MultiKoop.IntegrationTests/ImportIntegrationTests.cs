using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Excel'den üye içe aktarma: önizleme + hepsi-ya-da-hiçbiri. Test Excel'leri testte üretilir (gerçek veri yok).</summary>
public sealed class ImportIntegrationTests : IAsyncLifetime
{
    private ApiFactory _f = null!;
    private HttpClient _importer = null!;

    public async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(DbFactAttribute.ConnectionString)) return;
        _f = new ApiFactory();
        _f.CreateClient();
        _importer = _f.ClientFor((await _f.CreateUser(["accounting"])).UserId);
    }

    public async Task DisposeAsync() { if (_f is not null) await _f.DisposeAsync(); }

    private sealed record Row(string MemberNo, string Tc, string Name, string Phone);

    private static Row NewRow(string? memberNo = null, string? name = null) =>
        new(memberNo ?? ApiFactory.NewMemberNo(), ApiFactory.NewTc(), name ?? "İçe Aktarılan Üye", "0" + ApiFactory.NewPhone());

    /// <summary>Örnek dosya yapısı: başka sayfalar, üye sayfası "Ciftci_Uye_Listesi", başlık 4. satırda, ek sütunlar.</summary>
    private static byte[] Workbook(IEnumerable<Row> rows)
    {
        using var wb = new XLWorkbook();
        wb.AddWorksheet("Ay_Sonu_Mahsuplasma").Cell(1, 1).Value = "başka sayfa";
        var ws = wb.AddWorksheet("Ciftci_Uye_Listesi");
        ws.Cell(1, 1).Value = "ÜYE LİSTESİ";
        ws.Cell(2, 1).Value = "açıklama";
        string[] headers = ["Üye Kodu", "TC Kimlik No", "Adı Soyadı", "Cep Telefonu", "Mahalle / Mevki", "Hesap Durumu", "Önceki Dönem Devir Borcu (₺)"];
        for (var c = 0; c < headers.Length; c++) ws.Cell(4, c + 1).Value = headers[c];
        var r = 5;
        foreach (var row in rows)
        {
            ws.Cell(r, 1).Value = row.MemberNo;
            ws.Cell(r, 2).Value = row.Tc;
            ws.Cell(r, 3).Value = row.Name;
            ws.Cell(r, 4).Value = row.Phone;
            ws.Cell(r, 5).Value = "Mevki";
            ws.Cell(r, 6).Value = "OTP Bekliyor";
            ws.Cell(r, 7).Value = 100.5m;
            r++;
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static MultipartFormDataContent Upload(byte[] bytes, string fileName = "uyeler.xlsx")
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", fileName);
        content.Add(new StringContent(MultiKoop.Api.Common.Excel.ImportFileHash.Compute(bytes)), "expectedSha256"); // önizlemedeki özet (uygulamada zorunlu)
        return content;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await AccessTests.Json(r);

    [DbFact]
    public async Task Preview_reports_add_update_error_per_row_and_writes_nothing()
    {
        var existing = NewRow();
        Assert.Equal(HttpStatusCode.OK, (await _importer.PostAsync("/api/households/import/apply", Upload(Workbook([existing])))).StatusCode);

        var added = NewRow();
        var renamed = existing with { Name = "Yeni Ad" };
        var changedTc = NewRow(existing.MemberNo) ;                   // aynı üye no, farklı TC/telefon
        var preview = await _importer.PostAsync("/api/households/import/preview", Upload(Workbook([added, renamed])));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var body = await Json(preview);
        Assert.Equal(1, body.GetProperty("addCount").GetInt32());
        Assert.Equal(1, body.GetProperty("updateCount").GetInt32());
        Assert.Equal(0, body.GetProperty("errorCount").GetInt32());
        Assert.True(body.GetProperty("canApply").GetBoolean());
        Assert.DoesNotContain(added.Tc, body.GetRawText()); // TC maskeli

        var bad = await Json(await _importer.PostAsync("/api/households/import/preview", Upload(Workbook([changedTc]))));
        Assert.Equal(1, bad.GetProperty("errorCount").GetInt32());
        Assert.False(bad.GetProperty("canApply").GetBoolean());
        Assert.Contains("sorumlu değişimi", bad.GetProperty("rows")[0].GetProperty("errors")[0].GetString());

        Assert.False(await _f.WithDb((db, _) => db.Households.AnyAsync(h => h.MemberNo == added.MemberNo.ToUpperInvariant())));
    }

    [DbFact]
    public async Task Apply_is_all_or_nothing_when_any_row_has_error()
    {
        var good1 = NewRow(); var good2 = NewRow();
        var bad = NewRow() with { Tc = "123" };
        var r = await _importer.PostAsync("/api/households/import/apply", Upload(Workbook([good1, bad, good2])));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var body = await Json(r);
        Assert.Equal("validation_failed", body.GetProperty("code").GetString());
        Assert.True(body.GetProperty("errors").TryGetProperty("satir6", out _));

        Assert.Equal(0, await _f.WithDb((db, _) => db.Households.CountAsync(h => h.MemberNo == good1.MemberNo || h.MemberNo == good2.MemberNo)));
    }

    [DbFact]
    public async Task Apply_creates_households_persons_unactivated_users_and_audit_then_rerun_updates_only_name()
    {
        var rows = new[] { NewRow(), NewRow() };
        var first = await Json(await _importer.PostAsync("/api/households/import/apply", Upload(Workbook(rows))));
        Assert.Equal(2, first.GetProperty("addedCount").GetInt32());

        await _f.WithDb(async (db, p) =>
        {
            foreach (var row in rows)
            {
                var h = await db.Households.SingleAsync(x => x.MemberNo == row.MemberNo);
                var person = await db.Persons.SingleAsync(x => x.NationalIdHash == p.Hash(row.Tc));
                Assert.Equal(row.Tc, p.Decrypt(person.NationalIdEncrypted));
                Assert.StartsWith("+905", person.Phone);
                Assert.Equal(UserStatus.NotActivated, (await db.Users.SingleAsync(u => u.PersonId == person.Id)).Status);
                Assert.Equal(1, await db.HouseholdResponsibles.CountAsync(r => r.HouseholdId == h.Id && r.PersonId == person.Id && r.ValidTo == null));
            }
            var log = await db.AuditLogs.OrderByDescending(a => a.OccurredAt).FirstAsync(a => a.Operation == "ApplyMemberImportCommand");
            Assert.All(rows, row => Assert.DoesNotContain(row.Tc, log.Changes));
        });

        var again = await Json(await _importer.PostAsync("/api/households/import/apply", Upload(Workbook(rows.Select(r => r with { Name = "Güncel Ad" })))));
        Assert.Equal(0, again.GetProperty("addedCount").GetInt32());
        Assert.Equal(2, again.GetProperty("updatedCount").GetInt32());
        Assert.Equal("Güncel Ad", await _f.WithDb((db, _) => db.Households.Where(h => h.MemberNo == rows[0].MemberNo).Select(h => h.DisplayName).SingleAsync()));
    }

    [DbFact]
    public async Task Import_requires_permission_and_rejects_non_xlsx_and_garbage()
    {
        var cashier = _f.ClientFor((await _f.CreateUser(["cashier"])).UserId);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsync("/api/households/import/preview", Upload(Workbook([NewRow()])))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _f.CreateClient().PostAsync("/api/households/import/preview", Upload(Workbook([NewRow()])))).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await _importer.PostAsync("/api/households/import/preview", Upload(Workbook([NewRow()]), "uyeler.csv"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _importer.PostAsync("/api/households/import/preview", Upload("a,b\n1,2"u8.ToArray()))).StatusCode);
    }

    [DbFact]
    public async Task Invalid_checksum_tc_is_only_a_warning_in_testing_environment()
    {
        var row = NewRow() with { Tc = "12345678901" }; // kontrol hanesi uymuyor (örnek dosyadaki sahte TC'ler gibi)
        Assert.False(NationalId.IsValid(row.Tc));
        var body = await Json(await _importer.PostAsync("/api/households/import/preview", Upload(Workbook([row]))));
        Assert.Equal(1, body.GetProperty("addCount").GetInt32());
        Assert.NotEmpty(body.GetProperty("rows")[0].GetProperty("warnings").EnumerateArray());
    }

    [DbFact]
    public async Task Production_like_setting_makes_invalid_checksum_an_error()
    {
        await using var strict = new ApiFactory(new() { ["Import:EnforceNationalIdChecksum"] = "true" });
        strict.CreateClient();
        var client = strict.ClientFor((await strict.CreateUser(["accounting"])).UserId);
        var body = await Json(await client.PostAsync("/api/households/import/preview", Upload(Workbook([NewRow() with { Tc = "12345678901" }]))));
        Assert.Equal(1, body.GetProperty("errorCount").GetInt32());
    }

    [DbFact]
    public async Task Inactive_user_is_never_reopened_by_import_apply_is_409_and_preview_shows_row_error()
    {
        var inactive = await _f.CreateUser([], status: UserStatus.Inactive);
        var row = new Row(ApiFactory.NewMemberNo(), inactive.Tc, "Pasif Kişi", "0" + inactive.Phone);

        var preview = await Json(await _importer.PostAsync("/api/households/import/preview", Upload(Workbook([row]))));
        Assert.Equal(1, preview.GetProperty("errorCount").GetInt32());

        var apply = await _importer.PostAsync("/api/households/import/apply", Upload(Workbook([row])));
        Assert.Equal(HttpStatusCode.Conflict, apply.StatusCode);
        Assert.Equal("conflict", (await Json(apply)).GetProperty("code").GetString());
        Assert.Equal(UserStatus.Inactive, await _f.WithDb((db, _) => db.Users.Where(u => u.Id == inactive.UserId).Select(u => u.Status).SingleAsync()));
        Assert.False(await _f.WithDb((db, _) => db.Households.AnyAsync(h => h.MemberNo == row.MemberNo.ToUpperInvariant())));
    }

    [DbFact]
    public async Task System_owner_cannot_import()
    {
        var owner = _f.ClientFor((await _f.CreateUser(["system-owner"])).UserId);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync("/api/households/import/apply", Upload(Workbook([NewRow()])))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync("/api/households/import/preview", Upload(Workbook([NewRow()])))).StatusCode);
    }

    [DbFact]
    public async Task Apply_requires_the_previewed_file_hash_and_rejects_a_different_file()
    {
        var row = NewRow();
        var bytes = Workbook([row]);
        var preview = await Json(await _importer.PostAsync("/api/households/import/preview", Upload(bytes)));
        var hash = preview.GetProperty("fileSha256").GetString()!;
        Assert.Equal(MultiKoop.Api.Common.Excel.ImportFileHash.Compute(bytes), hash);

        // önizlemedeki dosyadan farklı dosya + eski özet: 409, hiçbir şey yazılmaz
        var different = Workbook([row, NewRow()]);
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(different);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", "uyeler.xlsx");
        content.Add(new StringContent(hash), "expectedSha256");
        Assert.Equal(HttpStatusCode.Conflict, (await _importer.PostAsync("/api/households/import/apply", content)).StatusCode);

        // özet yok: 400
        var noHash = new MultipartFormDataContent();
        var f2 = new ByteArrayContent(bytes);
        f2.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        noHash.Add(f2, "file", "uyeler.xlsx");
        Assert.Equal(HttpStatusCode.BadRequest, (await _importer.PostAsync("/api/households/import/apply", noHash)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await _importer.PostAsync("/api/households/import/apply", Upload(bytes))).StatusCode);
    }
}
