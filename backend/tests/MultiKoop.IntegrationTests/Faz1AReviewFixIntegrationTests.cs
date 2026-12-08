using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Permissions;

namespace MultiKoop.IntegrationTests;

/// <summary>Faz 1A reviewer bulgularının düzeltmeleri: mali rol ayrımı, sistem sahibi sert yasağı, son sistem sahibi, 409 eşlemesi, audit zenginleştirme.</summary>
public sealed class Faz1AReviewFixIntegrationTests : IAsyncLifetime
{
    private ApiFactory _f = null!;
    private const string Ss = "system-owner";

    public Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(DbFactAttribute.ConnectionString)) return Task.CompletedTask;
        _f = new ApiFactory();
        _f.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() { if (_f is not null) await _f.DisposeAsync(); }

    private static Task<JsonElement> Json(HttpResponseMessage r) => AccessTests.Json(r);
    private Task<HttpClient> As(params string[] roles) => _f.CreateUser(roles).ContinueWith(t => _f.ClientFor(t.Result.UserId));
    private static string RoleUrl(Guid user, Guid role) => $"/api/users/{user}/roles/{role}";

    private async Task<(Guid Id, string Key)> CustomRole(params string[] permissions)
    {
        var key = "t-" + Guid.NewGuid().ToString("N")[..12];
        var id = await _f.WithDb(async (db, _) =>
        {
            var role = new Role
            {
                Id = Guid.CreateVersion7(), Key = key, Name = "Test " + key, CreatedAt = DateTimeOffset.UtcNow,
                Permissions = permissions.Select(p => new RolePermission { PermissionCode = p }).ToList(),
            };
            db.Roles.Add(role);
            await db.SaveChangesAsync();
            return role.Id;
        });
        return (id, key);
    }

    // ---- Mali rol ayrımı ----
    [DbFact]
    public async Task Financial_role_assignment_needs_board_permission_and_non_financial_needs_system_owner()
    {
        var owner = await As(Ss); var board = await As("board");
        var target = await _f.CreateUser([]);
        var cashier = await _f.RoleId("cashier");     // mali: Advance.Payout vb.
        var waterman = await _f.RoleId("waterman");   // mali değil

        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync(RoleUrl(target.UserId, cashier), null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await board.PostAsync(RoleUrl(target.UserId, cashier), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await board.PostAsync(RoleUrl(target.UserId, waterman), null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync(RoleUrl(target.UserId, waterman), null)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await owner.DeleteAsync(RoleUrl(target.UserId, cashier))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await board.DeleteAsync(RoleUrl(target.UserId, cashier))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await board.DeleteAsync(RoleUrl(target.UserId, waterman))).StatusCode);
    }

    [DbFact]
    public async Task Create_staff_user_with_financial_role_is_forbidden_for_system_owner()
    {
        var owner = await As(Ss);
        var body = new { fullName = "Yeni Mali", nationalId = ApiFactory.NewTc(), phone = ApiFactory.NewPhone(), roleIds = new[] { await _f.RoleId("accounting") } };
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync("/api/users", body)).StatusCode);
    }

    [DbFact]
    public async Task Financial_role_can_never_reach_a_system_owner_and_vice_versa_whoever_asks()
    {
        var board = await As("board"); var owner = await As(Ss);
        var ssUser = await _f.CreateUser([Ss]);
        var cashier = await _f.RoleId("cashier");
        var r = await board.PostAsync(RoleUrl(ssUser.UserId, cashier), null);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("conflict", (await Json(r)).GetProperty("code").GetString());

        var financialUser = await _f.CreateUser(["accounting"]);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(RoleUrl(financialUser.UserId, await _f.RoleId(Ss)), null)).StatusCode);

        var roles = await _f.WithDb((db, _) => db.UserRoles.Where(u => u.UserId == ssUser.UserId).CountAsync());
        Assert.Equal(1, roles);
    }

    [DbFact]
    public async Task Role_package_financial_permissions_belong_to_board_and_non_financial_to_system_owner()
    {
        var owner = await As(Ss); var board = await As("board");
        var (roleId, _) = await CustomRole(Perm.Households.View);
        string Url() => $"/api/roles/{roleId}/permissions";

        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PutAsJsonAsync(Url(), new { permissions = new[] { Perm.Households.View, Perm.Ledger.View } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await board.PutAsJsonAsync(Url(), new { permissions = new[] { Perm.Households.View, Perm.Ledger.View } })).StatusCode);
        // artık mali rol: sistem sahibi mali olmayan izinleri de dahil bu pakette değişiklik yapamaz? Hayır: mali olmayan değişiklik Roles.Manage ile yapılır.
        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsJsonAsync(Url(), new { permissions = new[] { Perm.Households.View, Perm.Ledger.View, Perm.Stock.View } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await board.PutAsJsonAsync(Url(), new { permissions = new[] { Perm.Households.View, Perm.Ledger.View } })).StatusCode); // Stock.View (mali değil) çıkarıldı
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PutAsJsonAsync(Url(), new { permissions = new[] { Perm.Households.View, Perm.Stock.View } })).StatusCode); // Ledger.View (mali) çıkarıldı
        Assert.Equal(HttpStatusCode.OK, (await board.PutAsJsonAsync(Url(), new { permissions = new[] { Perm.Households.View, Perm.Stock.View } })).StatusCode);
    }

    [DbFact]
    public async Task Financial_permission_cannot_be_added_to_a_role_used_by_a_system_owner()
    {
        var board = await As("board");
        var (roleId, key) = await CustomRole(Perm.Households.View);
        var ssUser = await _f.CreateUser([Ss, key]);
        var r = await board.PutAsJsonAsync($"/api/roles/{roleId}/permissions", new { permissions = new[] { Perm.Households.View, Perm.Ledger.View } });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.DoesNotContain(Perm.Ledger.View, await _f.WithDb((db, _) => db.RolePermissions.Where(p => p.RoleId == roleId).Select(p => p.PermissionCode).ToListAsync()));
        Assert.NotEqual(Guid.Empty, ssUser.UserId);
    }

    [DbFact]
    public async Task System_owner_role_package_is_whitelisted_and_core_permissions_stay()
    {
        var owner = await As(Ss); var board = await As("board");
        var ssRole = await _f.RoleId(Ss);
        var current = await _f.WithDb((db, _) => db.RolePermissions.Where(p => p.RoleId == ssRole).Select(p => p.PermissionCode).ToListAsync());

        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync($"/api/roles/{ssRole}/permissions", new { permissions = current.Append(Perm.Households.Manage).ToArray() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync($"/api/roles/{ssRole}/permissions", new { permissions = current.Append(Perm.Milk.Create).ToArray() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await board.PutAsJsonAsync($"/api/roles/{ssRole}/permissions", new { permissions = current.Append(Perm.Ledger.View).ToArray() })).StatusCode);
        foreach (var core in RoleSeed.SystemOwnerCorePermissions)
        {
            var r = await owner.PutAsJsonAsync($"/api/roles/{ssRole}/permissions", new { permissions = current.Where(c => c != core).ToArray() });
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        }
        Assert.Equal(current.Order(), (await _f.WithDb((db, _) => db.RolePermissions.Where(p => p.RoleId == ssRole).Select(p => p.PermissionCode).ToListAsync())).Order());
    }

    [DbFact]
    public async Task Board_sees_users_and_roles_without_phone_and_owner_sees_phone()
    {
        var board = await As("board"); var owner = await As(Ss);
        var person = await _f.CreateUser(["waterman"]);

        var b = await Json(await board.GetAsync("/api/users?search=Test Kişi&pageSize=100"));
        Assert.All(b.GetProperty("items").EnumerateArray(), i => Assert.Equal(JsonValueKind.Null, i.GetProperty("phone").ValueKind));
        Assert.DoesNotContain(person.Tc, b.GetRawText());
        Assert.Equal(HttpStatusCode.OK, (await board.GetAsync("/api/roles")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await board.GetAsync("/api/permissions")).StatusCode);

        var o = await Json(await owner.GetAsync("/api/users?search=Test Kişi&pageSize=100"));
        Assert.Contains(o.GetProperty("items").EnumerateArray(), i => i.GetProperty("phone").ValueKind == JsonValueKind.String);

        var roles = await Json(await board.GetAsync("/api/roles"));
        Assert.True(roles.EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Kasiyer").GetProperty("isFinancial").GetBoolean());
        Assert.False(roles.EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Sucu").GetProperty("isFinancial").GetBoolean());
        // yetkisiz kullanıcı görmez
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("accounting")).GetAsync("/api/users")).StatusCode);
    }

    // ---- Hane yönetimi yalnızca muhasebe ----
    [DbFact]
    public async Task System_owner_sees_households_but_cannot_create_edit_or_change_responsible()
    {
        var owner = await As(Ss);
        var farmer = await _f.CreateUser([], withHousehold: true);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/households/{farmer.HouseholdId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync("/api/households", AccessTests_Body())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PutAsJsonAsync($"/api/households/{farmer.HouseholdId}", new { displayName = "X Y" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync($"/api/households/{farmer.HouseholdId}/responsible",
            new { newResponsible = new { fullName = "Z Z", nationalId = ApiFactory.NewTc(), phone = ApiFactory.NewPhone() } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/api/households/{farmer.HouseholdId}/deactivate", null)).StatusCode); // pasifleştirme SS'de var
    }

    private static object AccessTests_Body() => new
    {
        memberNo = ApiFactory.NewMemberNo(), displayName = "A B", notificationChannel = "App",
        responsible = new { fullName = "A B", nationalId = ApiFactory.NewTc(), phone = ApiFactory.NewPhone() },
    };

    // ---- Son aktif sistem sahibi ----
    private sealed class OwnerIsolation(Faz1AReviewFixIntegrationTests t, List<UserRole> saved)
    {
        public async Task Restore() => await t._f.WithDb(async (db, _) =>
        {
            var ssRole = await db.Roles.Where(r => r.Key == Ss).Select(r => r.Id).SingleAsync();
            await db.UserRoles.Where(ur => ur.RoleId == ssRole).ExecuteDeleteAsync();
            foreach (var ur in saved) db.UserRoles.Add(new UserRole { UserId = ur.UserId, RoleId = ur.RoleId, AssignedAt = ur.AssignedAt });
            await db.SaveChangesAsync();
        });
    }

    private async Task<OwnerIsolation> IsolateSystemOwners()
    {
        var ssRole = await _f.RoleId(Ss);
        var saved = await _f.WithDb((db, _) => db.UserRoles.AsNoTracking().Where(ur => ur.RoleId == ssRole).ToListAsync());
        await _f.WithDb((db, _) => db.UserRoles.Where(ur => ur.RoleId == ssRole).ExecuteDeleteAsync());
        return new OwnerIsolation(this, saved);
    }

    [DbFact]
    public async Task Last_active_system_owner_cannot_lose_role_or_be_deactivated_and_inactive_ones_do_not_count()
    {
        var iso = await IsolateSystemOwners();
        try
        {
            var (_, adminRoleKey) = await CustomRole(Perm.Users.Manage);
            var admin = _f.ClientFor((await _f.CreateUser([adminRoleKey])).UserId);
            var ss = await _f.RoleId(Ss);
            var a = await _f.CreateUser([Ss]); var b = await _f.CreateUser([Ss]);

            Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(RoleUrl(a.UserId, ss))).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync(RoleUrl(b.UserId, ss))).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/users/{b.UserId}/deactivate", null)).StatusCode);

            // a rolünü geri al; b pasifse yalnızca a aktif sayılır
            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(RoleUrl(a.UserId, ss), null)).StatusCode);
            await _f.WithDb(async (db, _) => { (await db.Users.SingleAsync(u => u.Id == b.UserId)).Status = UserStatus.Inactive; await db.SaveChangesAsync(); });
            Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync(RoleUrl(a.UserId, ss))).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/users/{a.UserId}/deactivate", null)).StatusCode);
        }
        finally { await iso.Restore(); }
    }

    [DbFact]
    public async Task Concurrent_removals_cannot_leave_the_system_without_active_system_owner()
    {
        var iso = await IsolateSystemOwners();
        try
        {
            var (_, adminRoleKey) = await CustomRole(Perm.Users.Manage);
            var adminUser = await _f.CreateUser([adminRoleKey]);
            var ss = await _f.RoleId(Ss);
            for (var round = 0; round < 5; round++)
            {
                var a = await _f.CreateUser([Ss]); var b = await _f.CreateUser([Ss]);
                var c1 = _f.ClientFor(adminUser.UserId); var c2 = _f.ClientFor(adminUser.UserId);
                var results = await Task.WhenAll(
                    Task.Run(() => c1.DeleteAsync(RoleUrl(a.UserId, ss))),
                    Task.Run(() => c2.DeleteAsync(RoleUrl(b.UserId, ss))));
                Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], results.Select(r => r.StatusCode).Order().ToArray());
                var activeOwners = await _f.WithDb((db, _) => db.Users.CountAsync(u => u.Status == UserStatus.Active && db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == ss)));
                Assert.Equal(1, activeOwners);
                await _f.WithDb(async (db, _) => { await db.UserRoles.Where(ur => ur.RoleId == ss).ExecuteDeleteAsync(); });
            }
        }
        finally { await iso.Restore(); }
    }

    [DbFact]
    public async Task Concurrent_deactivation_and_role_removal_are_also_serialized()
    {
        var iso = await IsolateSystemOwners();
        try
        {
            var (_, key) = await CustomRole(Perm.Users.Manage);
            var adminUser = await _f.CreateUser([key]);
            var ss = await _f.RoleId(Ss);
            var a = await _f.CreateUser([Ss]); var b = await _f.CreateUser([Ss]);
            var results = await Task.WhenAll(
                Task.Run(() => _f.ClientFor(adminUser.UserId).PostAsync($"/api/users/{a.UserId}/deactivate", null)),
                Task.Run(() => _f.ClientFor(adminUser.UserId).PostAsync($"/api/users/{b.UserId}/deactivate", null)));
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], results.Select(r => r.StatusCode).Order().ToArray());
            Assert.Equal(1, await _f.WithDb((db, _) => db.Users.CountAsync(u => u.Status == UserStatus.Active && db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == ss))));
        }
        finally { await iso.Restore(); }
    }

    // ---- Pasif kullanıcı ----
    [DbFact]
    public async Task Inactive_user_is_not_reopened_by_staff_creation_or_responsible_change_only_by_reactivate()
    {
        var owner = await As(Ss); var accountant = await As("accounting");
        var inactive = await _f.CreateUser([], status: UserStatus.Inactive);
        var waterman = await _f.RoleId("waterman");

        var staff = await owner.PostAsJsonAsync("/api/users", new { fullName = "Test Kişi", nationalId = inactive.Tc, phone = inactive.Phone, roleIds = new[] { waterman } });
        Assert.Equal(HttpStatusCode.Conflict, staff.StatusCode);

        var farmer = await _f.CreateUser([], withHousehold: true);
        var change = await accountant.PostAsJsonAsync($"/api/households/{farmer.HouseholdId}/responsible",
            new { newResponsible = new { fullName = "Test Kişi", nationalId = inactive.Tc, phone = inactive.Phone } });
        Assert.Equal(HttpStatusCode.Conflict, change.StatusCode);
        Assert.Equal(UserStatus.Inactive, await _f.WithDb((db, _) => db.Users.Where(u => u.Id == inactive.UserId).Select(u => u.Status).SingleAsync()));
        Assert.Equal(1, await _f.WithDb((db, _) => db.HouseholdResponsibles.CountAsync(r => r.HouseholdId == farmer.HouseholdId && r.ValidTo == null)));

        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/api/users/{inactive.UserId}/reactivate", null)).StatusCode);
        Assert.Equal(UserStatus.NotActivated, await _f.WithDb((db, _) => db.Users.Where(u => u.Id == inactive.UserId).Select(u => u.Status).SingleAsync()));
        Assert.Equal(HttpStatusCode.Created, (await owner.PostAsJsonAsync("/api/users", new { fullName = "Test Kişi", nationalId = inactive.Tc, phone = inactive.Phone, roleIds = new[] { waterman } })).StatusCode);
    }

    // ---- 23505 -> 409 ----
    [DbFact]
    public async Task Parallel_creation_with_same_member_no_gives_one_success_and_conflicts_never_500()
    {
        var accountant = await As("accounting");
        var memberNo = ApiFactory.NewMemberNo();
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            var r = await accountant.PostAsJsonAsync("/api/households", new
            {
                memberNo, displayName = "Paralel", notificationChannel = "App",
                responsible = new { fullName = "Paralel", nationalId = ApiFactory.NewTc(), phone = ApiFactory.NewPhone() },
            });
            return (r.StatusCode, Body: await r.Content.ReadAsStringAsync());
        })));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.DoesNotContain(results, r => (int)r.StatusCode >= 500);
        Assert.Equal(1, await _f.WithDb((db, _) => db.Households.CountAsync(h => h.MemberNo == memberNo)));
    }

    [DbFact]
    public async Task Parallel_creation_with_same_person_gives_one_success_and_conflicts_never_500()
    {
        var accountant = await As("accounting");
        var tc = ApiFactory.NewTc(); var phone = ApiFactory.NewPhone();
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            var r = await accountant.PostAsJsonAsync("/api/households", new
            {
                memberNo = ApiFactory.NewMemberNo(), displayName = "Paralel", notificationChannel = "App",
                responsible = new { fullName = "Paralel", nationalId = tc, phone },
            });
            return (r.StatusCode, Body: await r.Content.ReadAsStringAsync());
        })));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.All(results.Where(r => r.StatusCode == HttpStatusCode.Conflict), r =>
        {
            Assert.DoesNotContain(tc, r.Body);
            Assert.DoesNotContain(phone, r.Body);
            Assert.Contains("\"code\":\"conflict\"", r.Body.Replace(" ", ""));
        });
    }

    // ---- Audit zenginleştirme ----
    [DbFact]
    public async Task Audit_shows_role_name_financial_flag_target_name_and_permission_diff_with_structured_changes()
    {
        var board = await As("board"); var owner = await As(Ss);
        var target = await _f.CreateUser([]);
        var cashier = await _f.RoleId("cashier");
        Assert.Equal(HttpStatusCode.OK, (await board.PostAsync(RoleUrl(target.UserId, cashier), null)).StatusCode);

        var logs = await Json(await board.GetAsync("/api/audit-logs?operation=AssignRoleCommand&pageSize=50"));
        var item = logs.GetProperty("items").EnumerateArray().First(i =>
            i.GetProperty("details").ValueKind == JsonValueKind.Object && i.GetProperty("details").GetProperty("targetUserId").GetGuid() == target.UserId);
        var role = item.GetProperty("details").GetProperty("roles")[0];
        Assert.Equal("Kasiyer", role.GetProperty("name").GetString());
        Assert.Equal("cashier", role.GetProperty("key").GetString());
        Assert.True(role.GetProperty("isFinancial").GetBoolean());
        Assert.Equal("Test Kişi", item.GetProperty("targetUserName").GetString());
        Assert.Equal(JsonValueKind.Array, item.GetProperty("changes").ValueKind);
        Assert.Contains(item.GetProperty("changes").EnumerateArray(), c => c.GetProperty("entity").GetString() == "UserRole");

        // ad kayda yazılmaz (yalnızca okunurken çözülür), TC hiç yok
        var raw = await _f.WithDb((db, _) => db.AuditLogs.Where(a => a.Id == item.GetProperty("id").GetGuid()).Select(a => new { a.Details, a.Changes }).SingleAsync()).ContinueWith(t => t.Result.Details + t.Result.Changes);
        Assert.DoesNotContain("Test Kişi", raw);
        Assert.DoesNotContain(target.Tc, raw);

        // paket değişikliği: eklenen/çıkarılan kodlar + mali rol işareti
        var (roleId, _) = await CustomRole(Perm.Households.View);
        await board.PutAsJsonAsync($"/api/roles/{roleId}/permissions", new { permissions = new[] { Perm.Households.View, Perm.Ledger.View } });
        var pkg = await Json(await board.GetAsync("/api/audit-logs?operation=SetRolePermissionsCommand&pageSize=20"));
        var d = pkg.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("details")).First(x =>
            x.ValueKind == JsonValueKind.Object && x.GetProperty("roles")[0].GetProperty("id").GetGuid() == roleId);
        Assert.Equal([Perm.Ledger.View], d.GetProperty("addedPermissions").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.False(d.GetProperty("roleWasFinancial").GetBoolean());
        Assert.True(d.GetProperty("roleIsFinancial").GetBoolean());

        // sistem sahibi bu teknik kayıtları görür
        var ownerView = await Json(await owner.GetAsync("/api/audit-logs?operation=AssignRoleCommand&pageSize=5"));
        Assert.NotEmpty(ownerView.GetProperty("items").EnumerateArray());
    }

    [DbFact]
    public async Task Refused_financial_assignment_is_audited_as_failure_with_role_details()
    {
        var ownerUser = await _f.CreateUser([Ss]);
        var target = await _f.CreateUser([]);
        var r = await _f.ClientFor(ownerUser.UserId).PostAsync(RoleUrl(target.UserId, await _f.RoleId("accounting")), null);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        var log = await _f.WithDb((db, _) => db.AuditLogs.SingleAsync(a => a.ActorUserId == ownerUser.UserId && a.Operation == "AssignRoleCommand"));
        Assert.False(log.Success);
        Assert.Equal("forbidden", log.ErrorCode);
        Assert.Contains("accounting", log.Details);
    }

    // ---- Küçük bulgular ----
    [DbFact]
    public async Task Remove_role_returns_404_for_unknown_role_or_user()
    {
        var owner = await As(Ss);
        var user = await _f.CreateUser([]);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync(RoleUrl(user.UserId, Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync(RoleUrl(Guid.NewGuid(), await _f.RoleId("waterman")))).StatusCode);
    }

    [DbFact]
    public async Task Responsible_change_flags_when_existing_person_name_differs()
    {
        var accountant = await As("accounting");
        var existing = await _f.CreateUser([]); // adı "Test Kişi"
        var h1 = await _f.CreateUser([], withHousehold: true);
        var differs = await Json(await accountant.PostAsJsonAsync($"/api/households/{h1.HouseholdId}/responsible",
            new { newResponsible = new { fullName = "Başka Bir Ad", nationalId = existing.Tc, phone = existing.Phone } }));
        Assert.True(differs.GetProperty("existingNameKept").GetBoolean());
        Assert.Equal("Test Kişi", await _f.WithDb((db, _) => db.Persons.Where(p => p.Id == existing.PersonId).Select(p => p.FullName).SingleAsync()));

        var same = await _f.CreateUser([]);
        var h2 = await _f.CreateUser([], withHousehold: true);
        var ok = await Json(await accountant.PostAsJsonAsync($"/api/households/{h2.HouseholdId}/responsible",
            new { newResponsible = new { fullName = "test kişi", nationalId = same.Tc, phone = same.Phone } }));
        Assert.False(ok.GetProperty("existingNameKept").GetBoolean());
        var fresh = await Json(await accountant.PostAsJsonAsync($"/api/households/{h2.HouseholdId}/responsible",
            new { newResponsible = new { fullName = "Tam Yeni", nationalId = ApiFactory.NewTc(), phone = ApiFactory.NewPhone() } }));
        Assert.False(fresh.GetProperty("existingNameKept").GetBoolean());
    }

    [DbFact]
    public async Task Startup_fails_when_a_user_holds_system_owner_and_financial_role()
    {
        var u = await _f.CreateUser([Ss, "accounting"]);
        try
        {
            await using var broken = new ApiFactory();
            var ex = Assert.ThrowsAny<Exception>(() => broken.CreateClient());
            Assert.Contains("hem sistem sahibi rolü hem mali rol", ex.ToString());
        }
        finally
        {
            await _f.WithDb(async (db, _) => { await db.UserRoles.Where(x => x.UserId == u.UserId).ExecuteDeleteAsync(); });
        }
    }
}

/// <summary>Karar 9: SS'li kullanıcının rol birleşimi beyaz listeyi aşamaz (reviewer'ın ikinci tur senaryosu).</summary>
public sealed class SystemOwnerUnionIntegrationTests : IAsyncLifetime
{
    private ApiFactory _f = null!;
    public Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(DbFactAttribute.ConnectionString)) return Task.CompletedTask;
        _f = new ApiFactory();
        _f.CreateClient();
        return Task.CompletedTask;
    }
    public async Task DisposeAsync() { if (_f is not null) await _f.DisposeAsync(); }

    private async Task<(Guid Id, string Key)> Role(params string[] permissions)
    {
        var key = "t-" + Guid.NewGuid().ToString("N")[..12];
        var id = await _f.WithDb(async (db, _) =>
        {
            var role = new Role
            {
                Id = Guid.CreateVersion7(), Key = key, Name = "Test " + key, CreatedAt = DateTimeOffset.UtcNow,
                Permissions = permissions.Select(p => new RolePermission { PermissionCode = p }).ToList(),
            };
            db.Roles.Add(role);
            await db.SaveChangesAsync();
            return role.Id;
        });
        return (id, key);
    }

    private static readonly string[] Overflow = [Perm.Households.Manage, Perm.Households.Import, Perm.Audit.View, Perm.Milk.CorrectAny];

    [DbFact]
    public async Task Owner_cannot_escape_whitelist_by_adding_permissions_to_a_role_then_assigning_it_to_self()
    {
        var (roleId, _) = await Role(Perm.Water.Approve);
        var me = await _f.CreateUser([Ss]);
        var owner = _f.ClientFor(me.UserId);

        // Sucu'da SS'li kullanıcı yokken paket serbest (mali olmayan izinler SS'in alanı); atama aşamada reddedilir.
        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsJsonAsync($"/api/roles/{roleId}/permissions", new { permissions = Overflow })).StatusCode);
        var assign = await owner.PostAsync($"/api/users/{me.UserId}/roles/{roleId}", null);
        Assert.Equal(HttpStatusCode.Conflict, assign.StatusCode);
        Assert.Contains("izin listesi", await assign.Content.ReadAsStringAsync());
        var perms = (await AccessTests.Json(await owner.GetAsync("/api/me"))).GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToList();
        Assert.DoesNotContain(Perm.Households.Manage, perms);
    }

    [DbFact]
    public async Task Owner_cannot_add_out_of_whitelist_permission_to_a_role_it_already_holds_and_message_is_clear()
    {
        var (roleId, key) = await Role(Perm.Audit.ViewTechnical);
        var me = await _f.CreateUser([Ss, key]);   // rol başkalarında da var
        var other = await _f.CreateUser([key]);
        var owner = _f.ClientFor(me.UserId);

        var r = await owner.PutAsJsonAsync($"/api/roles/{roleId}/permissions", new { permissions = new[] { Perm.Audit.ViewTechnical, Perm.Households.Manage } });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.Contains("sistem sahibi", body);
        Assert.Contains(Perm.Households.Manage, body);
        Assert.DoesNotContain(Perm.Households.Manage, await _f.WithDb((db, _) => db.RolePermissions.Where(p => p.RoleId == roleId).Select(p => p.PermissionCode).ToListAsync()));

        // aynı paket, SS'li kullanıcısı olmayan rolde serbest
        var (freeRole, _) = await Role(Perm.Water.Approve);
        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsJsonAsync($"/api/roles/{freeRole}/permissions", new { permissions = Overflow })).StatusCode);
        Assert.NotEqual(Guid.Empty, other.UserId);
    }

    [DbFact]
    public async Task Create_staff_user_cannot_give_owner_overflow_role_and_financial_role_message_explains_two_steps()
    {
        var owner = _f.ClientFor((await _f.CreateUser([Ss])).UserId);
        var body = new { fullName = "Yeni Mali", nationalId = ApiFactory.NewTc(), phone = ApiFactory.NewPhone(), roleIds = new[] { await _f.RoleId("accounting") } };
        var r = await owner.PostAsJsonAsync("/api/users", body);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("iki adımda", await r.Content.ReadAsStringAsync());

        // SS rolüyle birlikte aşan rol (mali olmayan): 409
        var (overflow, _) = await Role(Perm.Households.Manage);
        var r2 = await owner.PostAsJsonAsync("/api/users", new { fullName = "Yeni SS", nationalId = ApiFactory.NewTc(), phone = ApiFactory.NewPhone(), roleIds = new[] { await _f.RoleId(Ss), overflow } });
        Assert.Equal(HttpStatusCode.Conflict, r2.StatusCode);
    }

    [DbFact]
    public async Task Startup_fails_when_owner_role_union_exceeds_whitelist()
    {
        var (_, key) = await Role(Perm.Households.Manage);
        var u = await _f.CreateUser([Ss, key]);
        try
        {
            await using var broken = new ApiFactory();
            var ex = Assert.ThrowsAny<Exception>(() => broken.CreateClient());
            Assert.Contains("izin listesini aşıyor", ex.ToString());
        }
        finally { await _f.WithDb(async (db, _) => { await db.UserRoles.Where(x => x.UserId == u.UserId).ExecuteDeleteAsync(); }); }
    }

    private const string Ss = "system-owner";
}
