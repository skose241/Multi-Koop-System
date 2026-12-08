using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Modules.Access.Features;

namespace MultiKoop.IntegrationTests;

/// <summary>Audit ekranı için: işlemi yapan / tarih süzgeçleri, hane ve etiket alanları, işlem türleri listesi.</summary>
public sealed class AuditViewTests : AuthTestBase
{
    private static string Iso(DateTimeOffset d) => Uri.EscapeDataString(d.ToUniversalTime().ToString("o"));

    private async Task<(ApiFactory.TestUser Farmer, ApiFactory.TestUser Accountant, string MemberNo)> Seed()
    {
        var farmer = await F.CreateUser([], withHousehold: true);
        var accountant = await F.CreateUser(["accounting"]);
        Assert.Equal(HttpStatusCode.OK, (await F.ClientFor(accountant.UserId).PostAsync($"/api/households/{farmer.HouseholdId}/otp-quota/reset", null)).StatusCode);
        var memberNo = await Db(db => db.Households.Where(h => h.Id == farmer.HouseholdId).Select(h => h.MemberNo).SingleAsync());
        return (farmer, accountant, memberNo);
    }

    [DbFact]
    public async Task Actor_and_date_range_filters_work_with_paging_and_existing_filters()
    {
        var (farmer, accountant, _) = await Seed();
        var board = F.ClientFor((await F.CreateUser(["board"])).UserId);

        var mine = await Json(await board.GetAsync($"/api/audit-logs?actorUserId={accountant.UserId}&pageSize=100"));
        var items = mine.GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.Equal(accountant.UserId.ToString(), i.GetProperty("actorUserId").GetString()));
        Assert.Equal(0, (await Json(await board.GetAsync($"/api/audit-logs?actorUserId={Guid.NewGuid()}"))).GetProperty("totalCount").GetInt32());

        var now = DateTimeOffset.UtcNow;
        Assert.True((await Json(await board.GetAsync($"/api/audit-logs?actorUserId={accountant.UserId}&from={Iso(now.AddMinutes(-5))}&to={Iso(now.AddMinutes(5))}"))).GetProperty("totalCount").GetInt32() >= 1);
        Assert.Equal(0, (await Json(await board.GetAsync($"/api/audit-logs?actorUserId={accountant.UserId}&from={Iso(now.AddHours(1))}"))).GetProperty("totalCount").GetInt32());
        Assert.Equal(0, (await Json(await board.GetAsync($"/api/audit-logs?actorUserId={accountant.UserId}&to={Iso(now.AddHours(-1))}"))).GetProperty("totalCount").GetInt32());

        // Mevcut süzgeçler + sayfalama birlikte
        var combined = await Json(await board.GetAsync($"/api/audit-logs?actorUserId={accountant.UserId}&operation=ResetOtpQuotaCommand&householdId={farmer.HouseholdId}&pageSize=1"));
        Assert.Equal(1, combined.GetProperty("items").GetArrayLength());
        Assert.Equal(1, combined.GetProperty("pageSize").GetInt32());
    }

    [DbFact]
    public async Task Single_day_range_includes_both_boundary_instants()
    {
        var (_, accountant, _) = await Seed();
        var board = F.ClientFor((await F.CreateUser(["board"])).UserId);
        var at = await Db(db => db.AuditLogs.Where(a => a.ActorUserId == accountant.UserId && a.Operation == "ResetOtpQuotaCommand").Select(a => a.OccurredAt).SingleAsync());
        // from == to == kaydın tam zamanı: iki uç da dahil
        Assert.Equal(1, (await Json(await board.GetAsync($"/api/audit-logs?actorUserId={accountant.UserId}&from={Iso(at)}&to={Iso(at)}"))).GetProperty("totalCount").GetInt32());
        // bir tik önce biten / sonra başlayan aralık dışarıda
        Assert.Equal(0, (await Json(await board.GetAsync($"/api/audit-logs?actorUserId={accountant.UserId}&to={Iso(at.AddTicks(-10))}"))).GetProperty("totalCount").GetInt32());
        Assert.Equal(0, (await Json(await board.GetAsync($"/api/audit-logs?actorUserId={accountant.UserId}&from={Iso(at.AddTicks(10))}"))).GetProperty("totalCount").GetInt32());
        // tek günlük aralık (gün başı - gün sonu, UTC)
        var day = new DateTimeOffset(at.UtcDateTime.Date, TimeSpan.Zero);
        Assert.Equal(1, (await Json(await board.GetAsync($"/api/audit-logs?actorUserId={accountant.UserId}&from={Iso(day)}&to={Iso(day.AddDays(1).AddTicks(-1))}"))).GetProperty("totalCount").GetInt32());
    }

    [DbFact]
    public async Task Unknown_permission_codes_in_a_role_survive_a_permissions_save()
    {
        var board = F.ClientFor((await F.CreateUser(["system-owner"])).UserId);
        var roleId = await F.RoleId("waterman");
        await Db(async db => { db.RolePermissions.Add(new MultiKoop.Api.Modules.Access.Domain.RolePermission { RoleId = roleId, PermissionCode = "Legacy.Old.Code" }); await db.SaveChangesAsync(); return 0; });
        try
        {
            var current = (await Json(await board.GetAsync("/api/roles"))).EnumerateArray().First(r => r.GetProperty("id").GetGuid() == roleId)
                .GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToList();
            Assert.DoesNotContain("Legacy.Old.Code", current); // listede gizli
            var r = await board.PutAsJsonAsync($"/api/roles/{roleId}/permissions", new { permissions = current });
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.True(await Db(db => db.RolePermissions.AnyAsync(p => p.RoleId == roleId && p.PermissionCode == "Legacy.Old.Code")));
        }
        finally
        {
            await Db(async db => { db.RolePermissions.RemoveRange(await db.RolePermissions.Where(p => p.PermissionCode == "Legacy.Old.Code").ToListAsync()); await db.SaveChangesAsync(); return 0; });
        }
    }

    [DbFact]
    public async Task Dto_carries_household_member_no_names_and_label_but_never_a_national_id()
    {
        var (farmer, accountant, memberNo) = await Seed();
        var board = F.ClientFor((await F.CreateUser(["board"])).UserId);
        var json = await Json(await board.GetAsync($"/api/audit-logs?operation=ResetOtpQuotaCommand&householdId={farmer.HouseholdId}"));
        var row = json.GetProperty("items")[0];
        Assert.Equal(memberNo, row.GetProperty("onBehalfOfHouseholdMemberNo").GetString());
        Assert.Equal("Test Hane", row.GetProperty("onBehalfOfHouseholdName").GetString());
        Assert.Equal("Test Kişi", row.GetProperty("actorName").GetString());
        Assert.Equal("OTP kotası sıfırlama", row.GetProperty("operationLabel").GetString());
        var raw = json.GetRawText();
        Assert.DoesNotContain(farmer.Tc, raw);
        Assert.DoesNotContain(accountant.Tc, raw);
    }

    [DbFact]
    public async Task System_owner_still_sees_only_technical_operations_and_cannot_use_filters_to_widen_it()
    {
        await Seed();
        var owner = F.ClientFor((await F.CreateUser(["system-owner"])).UserId);
        // Mali/teknik olmayan bir işlem türünü süzgeçle istese de görmez
        var r = await Json(await owner.GetAsync("/api/audit-logs?operation=CreateHouseholdCommand&pageSize=50"));
        Assert.Equal(0, r.GetProperty("totalCount").GetInt32());
        var all = await Json(await owner.GetAsync($"/api/audit-logs?from={Iso(DateTimeOffset.UtcNow.AddMinutes(-5))}&pageSize=100"));
        Assert.All(all.GetProperty("items").EnumerateArray(), i => Assert.Contains(i.GetProperty("operation").GetString(), TechnicalOperations.Names));
    }

    [DbFact]
    public async Task Operations_list_is_limited_by_permission_and_labelled()
    {
        var board = F.ClientFor((await F.CreateUser(["board"])).UserId);
        var owner = F.ClientFor((await F.CreateUser(["system-owner"])).UserId);
        var accountant = F.ClientFor((await F.CreateUser(["accounting"])).UserId);

        var boardOps = (await Json(await board.GetAsync("/api/audit-logs/operations"))).EnumerateArray().ToList();
        Assert.Contains(boardOps, o => o.GetProperty("code").GetString() == "CreateHouseholdCommand" && o.GetProperty("label").GetString() == "Hane oluşturma");
        Assert.All(boardOps, o => Assert.False(string.IsNullOrWhiteSpace(o.GetProperty("label").GetString())));

        var ownerOps = (await Json(await owner.GetAsync("/api/audit-logs/operations"))).EnumerateArray().Select(o => o.GetProperty("code").GetString()!).ToList();
        Assert.NotEmpty(ownerOps);
        Assert.All(ownerOps, c => Assert.Contains(c, TechnicalOperations.Names));
        Assert.DoesNotContain("CreateHouseholdCommand", ownerOps);
        Assert.Contains("LoginCommand", ownerOps);

        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.GetAsync("/api/audit-logs/operations")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await F.CreateClient().GetAsync("/api/audit-logs/operations")).StatusCode);
    }
}
