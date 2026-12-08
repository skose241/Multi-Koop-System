using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Excel;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 2 reviewer düzeltmeleri: kilit sırası, dönem koruma tetikleyicisi, çiftçi kapsamı, dosya özeti sözleşmesi.</summary>
public sealed class Faz2ReviewFixIntegrationTests : LedgerTestBase
{
    // ---- K3: çiftçi kapsamında genel metin, yönetici kapsamında tam ayrıntı ----
    [DbFact]
    public async Task Farmer_statement_hides_accounting_reason_and_actor_guid_but_staff_sees_both()
    {
        var h = await Farmer();
        var original = (await Charge(h.HouseholdId!.Value, 2m, 640m)).EntryId;
        var reversalId = (await Ok(await As(Muh).PostAsJsonAsync($"/api/ledger/entries/{original}/reverse", new { reason = "Gizli muhasebe gerekçesi" }))).GetProperty("id").GetGuid();
        var originalAt = await F.WithDb((db, _) => db.LedgerEntries.Where(e => e.Id == original).Select(e => e.OccurredAt).SingleAsync());

        var own = await Ok(await As(h).GetAsync($"/api/ledger/households/{h.HouseholdId}/statement"));
        var ownRev = own.GetProperty("entries").GetProperty("items").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == reversalId);
        Assert.Equal("Düzeltme kaydı", ownRev.GetProperty("description").GetString());
        Assert.DoesNotContain("Gizli", ownRev.GetRawText());
        Assert.Equal(original, ownRev.GetProperty("reversesEntryId").GetGuid());
        Assert.Equal(originalAt, ownRev.GetProperty("reversesEntryOccurredAt").GetDateTimeOffset());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, ownRev.GetProperty("actorUserId").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(ownRev.GetProperty("actorName").GetString())); // işlemi yapan personelin adı görünmeye devam eder
        Assert.DoesNotContain(Muh.UserId.ToString(), own.GetRawText());

        foreach (var staff in new[] { Muh, Board })
        {
            var all = await Ok(await As(staff).GetAsync($"/api/ledger/households/{h.HouseholdId}/statement"));
            var rev = all.GetProperty("entries").GetProperty("items").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == reversalId);
            Assert.Contains("Gizli muhasebe gerekçesi", rev.GetProperty("description").GetString());
            Assert.Equal(Muh.UserId, rev.GetProperty("actorUserId").GetGuid());
        }
    }

    // ---- K2: ters kayıt, hanenin ödeme kilidini bekler ----
    [DbFact]
    public async Task Reverse_waits_for_the_household_payout_lock()
    {
        var h = await Farmer();
        var original = (await Milk(h.HouseholdId!.Value, 100m, 10m)).EntryId;

        await using var conn = new Npgsql.NpgsqlConnection(DbFactAttribute.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var cmd = new Npgsql.NpgsqlCommand("SELECT pg_advisory_xact_lock(@k)", conn, tx))
        {
            cmd.Parameters.AddWithValue("k", AdvisoryLocks.KeyFor($"payout|{h.HouseholdId}"));
            await cmd.ExecuteNonQueryAsync();
        }
        var reversing = As(Muh).PostAsJsonAsync($"/api/ledger/entries/{original}/reverse", new { reason = "Kilit testi" });
        await Task.Delay(700);
        Assert.False(reversing.IsCompleted); // ödeme kilidini bekliyor
        await tx.CommitAsync();
        Assert.Equal(HttpStatusCode.OK, (await reversing).StatusCode);
    }

    // ---- Ö1: hakediş onayı ile açılış bakiyesi aktarımı eşzamanlı (sonraki dönem henüz yokken) ----
    [DbFact]
    public async Task Approve_and_opening_balance_apply_racing_with_the_next_period_missing_do_not_deadlock()
    {
        var a = await Farmer(); var b = await Farmer();
        await Milk(a.HouseholdId!.Value, 300m, 10m);
        var p1 = (await Periods()).Single();
        var d = await Prepare(p1.Id);
        AdvancePast(p1);
        Assert.Single(await Periods()); // sonraki dönem yok
        var memberNo = await F.WithDb((db, _) => db.Households.Where(x => x.Id == b.HouseholdId).Select(x => x.MemberNo).SingleAsync());
        var bytes = OpeningWorkbook(memberNo, 250m);

        var approve = Approve(p1.Id, d.GetProperty("revision").GetInt32());
        var apply = As(Muh).PostAsync("/api/ledger/opening-balances/import/apply", OpeningUpload(bytes));
        var all = Task.WhenAll(approve, apply);
        Assert.True(await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(60))) == all, "Kilitlenme: işlemler tamamlanmadı");

        Assert.True((int)(await approve).StatusCode < 500, await (await approve).Content.ReadAsStringAsync());
        Assert.True((int)(await apply).StatusCode < 500, await (await apply).Content.ReadAsStringAsync());
        var periods = await Periods();
        Assert.Equal(periods.Count, periods.Select(p => p.StartDate).Distinct().Count());
        Assert.Equal(PeriodStatus.Closed, periods.First().Status);
    }

    // ---- Ö3: settlement_periods koruma tetikleyicisi ----
    [DbFact]
    public async Task Closed_periods_cannot_be_reopened_shifted_or_deleted_at_the_database_level()
    {
        var h = await Farmer();
        await Milk(h.HouseholdId!.Value, 100m, 10m);
        var p1 = (await Periods()).Single();
        var d = await Prepare(p1.Id);
        AdvancePast(p1);
        await Ok(await Approve(p1.Id, d.GetProperty("revision").GetInt32()));
        var open = (await Periods()).Single(p => p.Status == PeriodStatus.Open);

        foreach (var sql in new[]
        {
            $"UPDATE settlement_periods SET status = 'Open' WHERE id = '{p1.Id}'",
            $"UPDATE settlement_periods SET end_date = end_date - 1 WHERE id = '{p1.Id}'",
            $"UPDATE settlement_periods SET start_date = start_date + 1 WHERE id = '{open.Id}'", // açık dönemin tarihi de değişmez
            $"DELETE FROM settlement_periods WHERE id = '{p1.Id}'",
            $"UPDATE settlement_periods SET closed_at = now() WHERE id = '{p1.Id}'",          // Closed->Closed: hiçbir kolon değişmez
            $"UPDATE settlement_periods SET closed_by_user_id = NULL WHERE id = '{p1.Id}'",
        })
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => F.WithDb((db, _) => db.Database.ExecuteSqlRawAsync(sql)));
            Assert.Equal("MKP07", Pg(ex)?.SqlState);
            var mapped = MultiKoop.Api.Common.Errors.DatabaseErrors.ToConflict(ex);
            Assert.Equal((409, "period_immutable"), (mapped!.StatusCode, mapped.Code));
        }
        var after = await Periods();
        Assert.Equal(PeriodStatus.Closed, after.Single(p => p.Id == p1.Id).Status);
        Assert.Equal(p1.EndDate, after.Single(p => p.Id == p1.Id).EndDate);
        Assert.NotNull(after.Single(p => p.Id == p1.Id).ClosedAt);
        Assert.Equal(Board.UserId, after.Single(p => p.Id == p1.Id).ClosedByUserId);
        // Açık dönemin kapanışı (Open->Closed) ve onayın kendisi çalışmaya devam eder (yukarıdaki Approve başarılı).
    }

    // ---- K5: dosya özeti sözleşmesi ----
    [DbFact]
    public async Task Opening_balance_apply_requires_the_previewed_file_hash()
    {
        var a = await Farmer();
        var memberNo = await F.WithDb((db, _) => db.Households.Where(x => x.Id == a.HouseholdId).Select(x => x.MemberNo).SingleAsync());
        var bytes = OpeningWorkbook(memberNo, 100m);
        var other = OpeningWorkbook(memberNo, 9999m);

        var preview = await Ok(await As(Muh).PostAsync("/api/ledger/opening-balances/import/preview", OpeningUpload(bytes)));
        var hash = preview.GetProperty("fileSha256").GetString()!;
        Assert.Equal(ImportFileHash.Compute(bytes), hash);

        // farklı dosya: 409, hiçbir şey yazılmaz; özet yok: 400
        Assert.Equal(HttpStatusCode.Conflict, (await As(Muh).PostAsync("/api/ledger/opening-balances/import/apply", OpeningUpload(other, hash: hash))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Muh).PostAsync("/api/ledger/opening-balances/import/apply", OpeningUpload(bytes, hash: ""))).StatusCode);
        Assert.Equal(0, await F.WithDb((db, _) => db.LedgerEntries.CountAsync()));

        Assert.Equal(HttpStatusCode.OK, (await As(Muh).PostAsync("/api/ledger/opening-balances/import/apply", OpeningUpload(bytes, hash: hash.ToUpperInvariant()))).StatusCode);
        Assert.Equal(-100m, await Balance(a.HouseholdId!.Value));
    }

    // ---- Dönem ayarı önizlemesi ----
    [DbFact]
    public async Task Settings_preview_start_day_computes_the_next_period_without_saving()
    {
        var today = TurkeyTime.ToLocalDate(F.Clock.GetUtcNow());
        var baseline = await Ok(await As(Board).GetAsync("/api/settlement/settings"));
        var storedDay = baseline.GetProperty("startDay").GetInt32();

        var preview = await Ok(await As(Board).GetAsync("/api/settlement/settings?previewStartDay=20"));
        var (s, e) = MultiKoop.Api.Modules.Ledger.Services.PeriodCalendar.Containing(today, 20);
        Assert.Equal((s.ToString("yyyy-MM-dd"), e.ToString("yyyy-MM-dd")), (preview.GetProperty("nextPeriodStart").GetString(), preview.GetProperty("nextPeriodEnd").GetString()));
        Assert.Equal(20, preview.GetProperty("previewStartDay").GetInt32());
        // mevcut alanlar kayıtlı ayara göre kalır ve hiçbir şey kaydedilmez
        Assert.Equal(storedDay, preview.GetProperty("startDay").GetInt32());
        Assert.Equal(baseline.GetProperty("isDefault").GetBoolean(), preview.GetProperty("isDefault").GetBoolean());
        Assert.Equal(0, await F.WithDb((db, _) => db.PeriodSettings.CountAsync(x => x.StartDay == 20)));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, baseline.GetProperty("previewStartDay").ValueKind);

        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).GetAsync("/api/settlement/settings?previewStartDay=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await As(Board).GetAsync("/api/settlement/settings?previewStartDay=29")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As(await Farmer()).GetAsync("/api/settlement/settings?previewStartDay=5")).StatusCode);
    }

    [DbFact]
    public async Task Settings_preview_with_existing_periods_continues_after_the_last_period_without_side_effects()
    {
        var h = await Farmer();
        await Milk(h.HouseholdId!.Value, 10m, 10m);
        var p1 = (await Periods()).Single();
        var before = await Periods();

        var preview = await Ok(await As(Board).GetAsync("/api/settlement/settings?previewStartDay=20"));
        var (s, e) = MultiKoop.Api.Modules.Ledger.Services.PeriodCalendar.After(p1.EndDate, 20);
        Assert.Equal((s.ToString("yyyy-MM-dd"), e.ToString("yyyy-MM-dd")), (preview.GetProperty("nextPeriodStart").GetString(), preview.GetProperty("nextPeriodEnd").GetString()));
        Assert.Equal(p1.EndDate.AddDays(1), s);
        // yan etki yok: ayar kaydı ve dönem listesi değişmedi
        Assert.Equal(0, await F.WithDb((db, _) => db.PeriodSettings.CountAsync(x => x.StartDay == 20)));
        var after = await Periods();
        Assert.Equal(before.Select(p => (p.Id, p.StartDate, p.EndDate, p.Status)), after.Select(p => (p.Id, p.StartDate, p.EndDate, p.Status)));
        var plain = await Ok(await As(Board).GetAsync("/api/settlement/settings"));
        Assert.Equal(plain.GetProperty("startDay").GetInt32(), preview.GetProperty("startDay").GetInt32());
    }

    private static byte[] OpeningWorkbook(string memberNo, decimal amount)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Ciftci_Uye_Listesi");
        ws.Cell(1, 1).Value = "Üye Kodu"; ws.Cell(1, 2).Value = "Adı Soyadı"; ws.Cell(1, 3).Value = "Önceki Dönem Devir Borcu";
        ws.Cell(2, 1).Value = memberNo; ws.Cell(2, 2).Value = "Ad Soyad"; ws.Cell(2, 3).Value = amount;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static MultipartFormDataContent OpeningUpload(byte[] bytes, string? hash = null)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", "acilis.xlsx");
        content.Add(new StringContent(hash ?? ImportFileHash.Compute(bytes)), "expectedSha256");
        return content;
    }
}
