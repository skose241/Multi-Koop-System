using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Households.Domain;
using Npgsql;

namespace MultiKoop.IntegrationTests;

public sealed class AccessTests : IAsyncLifetime
{
    private ApiFactory _f = null!;

    public Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(DbFactAttribute.ConnectionString)) return Task.CompletedTask;
        _f = new ApiFactory();
        _f.CreateClient(); // başlat: migration + rol seed
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() { if (_f is not null) await _f.DisposeAsync(); }

    internal static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    internal static object NewHouseholdBody(string memberNo, string tc, string phone, string name = "Audit Çiftçi") => new
    {
        memberNo, displayName = name, notificationChannel = "App",
        responsible = new { fullName = name, nationalId = tc, phone },
    };

    [DbFact]
    public async Task Health_is_anonymous() =>
        Assert.Equal(HttpStatusCode.OK, (await _f.CreateClient().GetAsync("/api/health")).StatusCode);

    [DbFact]
    public async Task No_token_is_401_with_problem_code()
    {
        var r = await _f.CreateClient().GetAsync("/api/households");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal("unauthorized", (await Json(r)).GetProperty("code").GetString());
    }

    [DbFact]
    public async Task Garbage_token_is_401()
    {
        var c = _f.CreateClient();
        c.DefaultRequestHeaders.Authorization = new("Bearer", "abc.def.ghi");
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/me")).StatusCode);
    }

    [DbFact]
    public async Task User_without_permission_is_403_forbidden_and_with_permission_is_200()
    {
        var nobody = await _f.CreateUser([]);
        var r = await _f.ClientFor(nobody.UserId).GetAsync("/api/households");
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal("forbidden", (await Json(r)).GetProperty("code").GetString());

        var cashier = await _f.CreateUser(["cashier"]);
        Assert.Equal(HttpStatusCode.OK, (await _f.ClientFor(cashier.UserId).GetAsync("/api/households")).StatusCode);
    }

    [DbFact]
    public async Task Me_returns_role_permissions_plus_household_baseline()
    {
        var farmer = await _f.CreateUser(["cashier"], withHousehold: true);
        var me = await Json(await _f.ClientFor(farmer.UserId).GetAsync("/api/me"));
        Assert.Equal(farmer.HouseholdId, me.GetProperty("householdId").GetGuid());
        var perms = me.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToList();
        Assert.Contains(Perm.Credit.SaleCreate, perms);
        Assert.Contains(Perm.Households.ViewOwn, perms);
        Assert.Contains(Perm.Stock.View, perms);
        Assert.DoesNotContain(Perm.Ledger.View, perms);
    }

    [DbFact]
    public async Task Inactive_unknown_or_unactivated_user_token_is_rejected()
    {
        var u = await _f.CreateUser([], status: UserStatus.NotActivated);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _f.ClientFor(u.UserId).GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _f.ClientFor(Guid.NewGuid()).GetAsync("/api/me")).StatusCode);
    }

    [DbFact]
    public async Task Own_scope_user_sees_only_own_household_and_cannot_read_or_change_others()
    {
        var a = await _f.CreateUser([], withHousehold: true);
        var b = await _f.CreateUser([], withHousehold: true);
        var client = _f.ClientFor(a.UserId);

        var list = await Json(await client.GetAsync("/api/households?pageSize=100"));
        var ids = list.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([a.HouseholdId!.Value], ids);
        Assert.Equal(1, list.GetProperty("totalCount").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/households/{a.HouseholdId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/households/{b.HouseholdId}")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/households/{a.HouseholdId}/notification-channel", new { channel = "Sms" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/api/households/{b.HouseholdId}/notification-channel", new { channel = "Sms" })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/households/{a.HouseholdId}/deactivate", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/users")).StatusCode);

        var channel = await _f.WithDb((db, _) => db.Households.Where(h => h.Id == b.HouseholdId).Select(h => h.NotificationChannel).SingleAsync());
        Assert.Equal(NotificationChannel.App, channel);
    }

    [DbFact]
    public async Task Basic_role_sees_only_name_and_member_no_while_full_role_sees_masked_tc_and_phone()
    {
        var farmer = await _f.CreateUser([], withHousehold: true);
        var cashier = _f.ClientFor((await _f.CreateUser(["cashier"])).UserId);
        var accountant = _f.ClientFor((await _f.CreateUser(["accounting"])).UserId);

        var basic = await Json(await cashier.GetAsync($"/api/households/{farmer.HouseholdId}"));
        var h = basic.GetProperty("household");
        Assert.Equal(JsonValueKind.Null, h.GetProperty("responsible").ValueKind);
        Assert.Equal(JsonValueKind.Null, h.GetProperty("notificationChannel").ValueKind);
        Assert.Equal(JsonValueKind.Null, basic.GetProperty("responsibleHistory").ValueKind);
        Assert.DoesNotContain(farmer.Tc, basic.GetRawText());
        Assert.DoesNotContain(farmer.Phone, basic.GetRawText());

        var full = await Json(await accountant.GetAsync($"/api/households/{farmer.HouseholdId}"));
        var resp = full.GetProperty("household").GetProperty("responsible");
        Assert.Equal(farmer.Tc[..3] + "******" + farmer.Tc[9..], resp.GetProperty("maskedNationalId").GetString());
        Assert.Equal("+90" + farmer.Phone, resp.GetProperty("phone").GetString());
        Assert.DoesNotContain(farmer.Tc, full.GetRawText());
        Assert.Single(full.GetProperty("responsibleHistory").EnumerateArray());
    }

    [DbFact]
    public async Task Search_by_member_no_and_name_with_paging()
    {
        var u = await _f.CreateUser([], withHousehold: true);
        var memberNo = await _f.WithDb((db, _) => db.Households.Where(h => h.Id == u.HouseholdId).Select(h => h.MemberNo).SingleAsync());
        var client = _f.ClientFor((await _f.CreateUser(["accounting"])).UserId);

        var byNo = await Json(await client.GetAsync($"/api/households?search={memberNo[1..9]}&pageSize=5"));
        Assert.Contains(byNo.GetProperty("items").EnumerateArray(), i => i.GetProperty("memberNo").GetString() == memberNo);
        var none = await Json(await client.GetAsync("/api/households?search=zzzz-yok-boyle-biri"));
        Assert.Equal(0, none.GetProperty("totalCount").GetInt32());
        var paged = await Json(await client.GetAsync("/api/households?pageSize=1&page=1"));
        Assert.Single(paged.GetProperty("items").EnumerateArray());
        Assert.Equal(1, paged.GetProperty("pageSize").GetInt32());
    }

    // ---- Önbellek ----
    private async Task<(Guid RoleId, string Key)> CreateCustomRole(bool forbidsFinancial = false, params string[] permissions)
    {
        var key = "t-" + Guid.NewGuid().ToString("N")[..12];
        var id = await _f.WithDb(async (db, _) =>
        {
            var role = new Role
            {
                Id = Guid.CreateVersion7(), Key = key, Name = "Test " + key, CreatedAt = DateTimeOffset.UtcNow,
                ForbidsFinancialPermissions = forbidsFinancial,
                Permissions = permissions.Select(p => new RolePermission { PermissionCode = p }).ToList(),
            };
            db.Roles.Add(role);
            await db.SaveChangesAsync();
            return role.Id;
        });
        return (id, key);
    }

    [DbFact]
    public async Task Role_permission_change_takes_effect_on_next_request_via_cache_invalidation()
    {
        var (roleId, key) = await CreateCustomRole(false, Perm.Households.View);
        var user = await _f.CreateUser([key]);
        var owner = _f.ClientFor((await _f.CreateUser(["system-owner"])).UserId);
        var client = _f.ClientFor(user.UserId);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/households")).StatusCode);   // önbelleğe girdi
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/users")).StatusCode);

        var change = await owner.PutAsJsonAsync($"/api/roles/{roleId}/permissions", new { permissions = new[] { Perm.Users.Manage } });
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/households")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/users")).StatusCode);
    }

    [DbFact]
    public async Task User_role_assignment_and_removal_take_effect_on_next_request()
    {
        var user = await _f.CreateUser([]);
        var owner = _f.ClientFor((await _f.CreateUser(["system-owner"])).UserId);
        var client = _f.ClientFor(user.UserId);
        var cashierId = await _f.RoleId("waterman"); // mali olmayan rol (kasiyer mali roldür: yalnızca yönetim kurulu atar)

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/households")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/api/users/{user.UserId}/roles/{cashierId}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/households")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.DeleteAsync($"/api/users/{user.UserId}/roles/{cashierId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/households")).StatusCode);
    }

    [DbFact]
    public async Task Deactivating_user_makes_existing_token_fail_immediately()
    {
        var user = await _f.CreateUser(["cashier"]);
        var owner = _f.ClientFor((await _f.CreateUser(["system-owner"])).UserId);
        var client = _f.ClientFor(user.UserId);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/api/users/{user.UserId}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
    }

    // ---- Sistem sahibi / mali izin ----
    [DbFact]
    public async Task System_owner_role_rejects_financial_permission_via_api_and_leaves_package_unchanged()
    {
        var owner = _f.ClientFor((await _f.CreateUser(["system-owner"])).UserId);
        var ssRole = await _f.RoleId("system-owner");
        var before = await _f.WithDb((db, _) => db.RolePermissions.Where(p => p.RoleId == ssRole).Select(p => p.PermissionCode).OrderBy(c => c).ToListAsync());

        var r = await owner.PutAsJsonAsync($"/api/roles/{ssRole}/permissions", new { permissions = before.Append(Perm.Ledger.View).ToArray() });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("mali izin", await r.Content.ReadAsStringAsync());

        var after = await _f.WithDb((db, _) => db.RolePermissions.Where(p => p.RoleId == ssRole).Select(p => p.PermissionCode).OrderBy(c => c).ToListAsync());
        Assert.Equal(before, after);
    }

    [DbFact]
    public async Task Only_roles_manage_holder_can_edit_role_packages_and_unknown_codes_are_rejected()
    {
        var (roleId, _) = await CreateCustomRole(false, Perm.Households.View);
        var accountant = _f.ClientFor((await _f.CreateUser(["accounting"])).UserId);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PutAsJsonAsync($"/api/roles/{roleId}/permissions", new { permissions = Array.Empty<string>() })).StatusCode);
        var owner = _f.ClientFor((await _f.CreateUser(["system-owner"])).UserId);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync($"/api/roles/{roleId}/permissions", new { permissions = new[] { "Yok.Boyle" } })).StatusCode);
    }

    [DbFact]
    public async Task Startup_fails_when_database_gives_forbidden_role_a_financial_permission()
    {
        var ssRole = await _f.RoleId("system-owner");
        await _f.WithDb(async (db, _) => { db.RolePermissions.Add(new RolePermission { RoleId = ssRole, PermissionCode = Perm.Ledger.View }); await db.SaveChangesAsync(); });
        try
        {
            await using var broken = new ApiFactory();
            var ex = Assert.ThrowsAny<Exception>(() => broken.CreateClient());
            Assert.Contains("Mali izin yasaklı", ex.ToString());
        }
        finally
        {
            await _f.WithDb(async (db, _) => { await db.RolePermissions.Where(p => p.RoleId == ssRole && p.PermissionCode == Perm.Ledger.View).ExecuteDeleteAsync(); });
        }
    }

    [DbFact]
    public async Task Seed_does_not_overwrite_changed_role()
    {
        var cashierId = await _f.RoleId("cashier");
        await _f.WithDb(async (db, _) => { db.RolePermissions.Add(new RolePermission { RoleId = cashierId, PermissionCode = Perm.Reports.View }); await db.SaveChangesAsync(); });
        try
        {
            await using var second = new ApiFactory();
            second.CreateClient(); // seed yeniden çalışır
            var codes = await _f.WithDb((db, _) => db.RolePermissions.Where(p => p.RoleId == cashierId).Select(p => p.PermissionCode).ToListAsync());
            Assert.Contains(Perm.Reports.View, codes);
            Assert.Equal(1, await _f.WithDb((db, _) => db.Roles.CountAsync(r => r.Key == "cashier")));
        }
        finally
        {
            await _f.WithDb(async (db, _) => { await db.RolePermissions.Where(p => p.RoleId == cashierId && p.PermissionCode == Perm.Reports.View).ExecuteDeleteAsync(); });
        }
    }

    // ---- Audit ----
    [DbFact]
    public async Task Command_writes_audit_with_actor_household_and_kvkk_rules()
    {
        var actor = await _f.CreateUser(["accounting"]);
        var client = _f.ClientFor(actor.UserId);
        var tc = ApiFactory.NewTc(); var phone = ApiFactory.NewPhone(); var memberNo = ApiFactory.NewMemberNo();

        var r = await client.PostAsJsonAsync("/api/households", NewHouseholdBody(memberNo, tc, phone, "Mahrem Ad Soyad"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await Json(r)).GetProperty("id").GetGuid();

        var (log, hash) = await _f.WithDb(async (db, p) => (await db.AuditLogs.SingleAsync(a => a.OnBehalfOfHouseholdId == id), p.Hash(tc)));
        Assert.Equal("CreateHouseholdCommand", log.Operation);
        Assert.True(log.Success);
        Assert.Equal(actor.UserId, log.ActorUserId);
        Assert.Contains(memberNo, log.Changes);
        Assert.Contains("Household", log.Changes);
        foreach (var secret in new[] { tc, hash, "Mahrem Ad Soyad", "+90" + phone })
            Assert.DoesNotContain(secret, log.Changes);
        Assert.DoesNotContain("NationalId", log.Changes);
        Assert.Contains("FullName", log.Changes); // yalnızca "değişti"
    }

    [DbFact]
    public async Task Failed_command_rolls_back_business_data_and_records_separate_failure_audit()
    {
        var actor = await _f.CreateUser(["accounting"]);
        var client = _f.ClientFor(actor.UserId);
        var memberNo = ApiFactory.NewMemberNo();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/households", NewHouseholdBody(memberNo, ApiFactory.NewTc(), ApiFactory.NewPhone()))).StatusCode);

        var tc2 = ApiFactory.NewTc();
        var dup = await client.PostAsJsonAsync("/api/households", NewHouseholdBody(memberNo, tc2, ApiFactory.NewPhone()));
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        var (persons, failures) = await _f.WithDb(async (db, p) =>
            (await db.Persons.CountAsync(x => x.NationalIdHash == p.Hash(tc2)),
             await db.AuditLogs.CountAsync(a => a.ActorUserId == actor.UserId && !a.Success && a.ErrorCode == "conflict")));
        Assert.Equal(0, persons);
        Assert.Equal(1, failures);
    }

    [DbFact]
    public async Task Failure_after_partial_writes_leaves_no_partial_data()
    {
        // Kişi hazırlanır; telefon çakışması veritabanı kısıtında patlar: hiçbir şey kalmamalı.
        var actor = await _f.CreateUser(["accounting"]);
        var existing = await _f.CreateUser([]);
        var tc = ApiFactory.NewTc();
        var r = await _f.ClientFor(actor.UserId).PostAsJsonAsync("/api/households", NewHouseholdBody(ApiFactory.NewMemberNo(), tc, existing.Phone));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(0, await _f.WithDb((db, p) => db.Persons.CountAsync(x => x.NationalIdHash == p.Hash(tc))));
    }

    [DbFact]
    public async Task Validation_failure_is_400_and_not_audited_and_authorization_runs_before_validation()
    {
        var actor = await _f.CreateUser(["accounting"]);
        var before = await _f.WithDb((db, _) => db.AuditLogs.CountAsync(a => a.ActorUserId == actor.UserId));
        var bad = await _f.ClientFor(actor.UserId).PostAsJsonAsync("/api/households", NewHouseholdBody("", "123", "12"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(before, await _f.WithDb((db, _) => db.AuditLogs.CountAsync(a => a.ActorUserId == actor.UserId)));

        var cashier = _f.ClientFor((await _f.CreateUser(["cashier"])).UserId);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync("/api/households", NewHouseholdBody("", "123", "12"))).StatusCode);
    }

    [DbFact]
    public async Task Audit_table_rejects_update_delete_and_truncate_at_database_level()
    {
        var actor = await _f.CreateUser(["accounting"]);
        await _f.ClientFor(actor.UserId).PostAsJsonAsync("/api/households", NewHouseholdBody(ApiFactory.NewMemberNo(), ApiFactory.NewTc(), ApiFactory.NewPhone()));
        await _f.WithDb(async (db, _) =>
        {
            Assert.True(await db.AuditLogs.AnyAsync());
            foreach (var sql in new[] { "UPDATE audit_logs SET operation = 'x'", "DELETE FROM audit_logs", "TRUNCATE audit_logs" })
            {
                var ex = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(sql));
                var pg = ex as PostgresException ?? ex.InnerException as PostgresException;
                Assert.NotNull(pg);
                Assert.Contains("degistirilemez", pg.MessageText);
            }
        });
    }

    // ---- Sorumlu değişimi ----
    [DbFact]
    public async Task Responsible_change_closes_old_keeps_history_creates_user_and_deactivates_old_user()
    {
        var accountant = _f.ClientFor((await _f.CreateUser(["accounting"])).UserId);
        var tcA = ApiFactory.NewTc();
        var create = await accountant.PostAsJsonAsync("/api/households", NewHouseholdBody(ApiFactory.NewMemberNo(), tcA, ApiFactory.NewPhone(), "Eski Sorumlu"));
        var hid = (await Json(create)).GetProperty("id").GetGuid();
        var (userA, personA) = await _f.WithDb(async (db, p) =>
        {
            var person = await db.Persons.SingleAsync(x => x.NationalIdHash == p.Hash(tcA));
            var u = await db.Users.SingleAsync(x => x.PersonId == person.Id);
            Assert.Equal(UserStatus.NotActivated, u.Status);
            u.Status = UserStatus.Active;
            await db.SaveChangesAsync();
            return (u.Id, person.Id);
        });
        Assert.Equal(HttpStatusCode.OK, (await _f.ClientFor(userA).GetAsync("/api/me")).StatusCode);

        var tcB = ApiFactory.NewTc();
        var change = await accountant.PostAsJsonAsync($"/api/households/{hid}/responsible",
            new { newResponsible = new { fullName = "Yeni Sorumlu", nationalId = tcB, phone = ApiFactory.NewPhone() } });
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);

        var detail = await Json(await accountant.GetAsync($"/api/households/{hid}"));
        var history = detail.GetProperty("responsibleHistory").EnumerateArray().ToList();
        Assert.Equal(2, history.Count);
        Assert.Equal(1, history.Count(h => h.GetProperty("validTo").ValueKind == JsonValueKind.Null));
        Assert.Equal("Yeni Sorumlu", detail.GetProperty("household").GetProperty("responsible").GetProperty("fullName").GetString());
        var old = history.Single(h => h.GetProperty("validTo").ValueKind != JsonValueKind.Null);
        Assert.Equal(personA, old.GetProperty("personId").GetGuid());
        Assert.Equal("Eski Sorumlu", old.GetProperty("fullName").GetString());

        await _f.WithDb(async (db, p) =>
        {
            Assert.Equal(UserStatus.Inactive, (await db.Users.SingleAsync(u => u.Id == userA)).Status);
            var newPerson = await db.Persons.SingleAsync(x => x.NationalIdHash == p.Hash(tcB));
            Assert.Equal(UserStatus.NotActivated, (await db.Users.SingleAsync(u => u.PersonId == newPerson.Id)).Status);
            Assert.Equal(2, await db.HouseholdResponsibles.CountAsync(r => r.HouseholdId == hid));
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await _f.ClientFor(userA).GetAsync("/api/me")).StatusCode);
    }

    [DbFact]
    public async Task Responsible_change_keeps_old_users_with_other_roles_active()
    {
        var accountant = _f.ClientFor((await _f.CreateUser(["accounting"])).UserId);
        var staff = await _f.CreateUser(["cashier"], withHousehold: true);
        var change = await accountant.PostAsJsonAsync($"/api/households/{staff.HouseholdId}/responsible",
            new { newResponsible = new { fullName = "Başka", nationalId = ApiFactory.NewTc(), phone = ApiFactory.NewPhone() } });
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        Assert.Equal(UserStatus.Active, await _f.WithDb((db, _) => db.Users.Where(u => u.Id == staff.UserId).Select(u => u.Status).SingleAsync()));
        var me = await Json(await _f.ClientFor(staff.UserId).GetAsync("/api/me"));
        Assert.Equal(JsonValueKind.Null, me.GetProperty("householdId").ValueKind);
    }

    [DbFact]
    public async Task Responsible_change_rejects_phone_or_person_conflicts()
    {
        var accountant = _f.ClientFor((await _f.CreateUser(["accounting"])).UserId);
        var a = await _f.CreateUser([], withHousehold: true);
        var b = await _f.CreateUser([], withHousehold: true);
        Assert.Equal(HttpStatusCode.Conflict, (await accountant.PostAsJsonAsync($"/api/households/{a.HouseholdId}/responsible",
            new { newResponsible = new { fullName = "X", nationalId = b.Tc, phone = b.Phone } })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await accountant.PostAsJsonAsync($"/api/households/{a.HouseholdId}/responsible",
            new { newResponsible = new { fullName = "X", nationalId = b.Tc, phone = ApiFactory.NewPhone() } })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await accountant.PostAsJsonAsync($"/api/households/{a.HouseholdId}/responsible",
            new { newResponsible = new { fullName = "X", nationalId = ApiFactory.NewTc(), phone = b.Phone } })).StatusCode);
    }

    [DbFact]
    public async Task Database_enforces_single_active_responsible_and_unique_phone()
    {
        var a = await _f.CreateUser([], withHousehold: true);
        var b = await _f.CreateUser([]);
        var c = await _f.CreateUser([], withHousehold: true);
        var now = DateTimeOffset.UtcNow;
        await Assert.ThrowsAsync<DbUpdateException>(() => _f.WithDb(async (db, _) =>
        {
            db.HouseholdResponsibles.Add(new HouseholdResponsible { Id = Guid.CreateVersion7(), HouseholdId = a.HouseholdId!.Value, PersonId = b.PersonId, ValidFrom = now });
            await db.SaveChangesAsync();
        }));
        await Assert.ThrowsAsync<DbUpdateException>(() => _f.WithDb(async (db, _) =>
        {
            db.HouseholdResponsibles.Add(new HouseholdResponsible { Id = Guid.CreateVersion7(), HouseholdId = c.HouseholdId!.Value, PersonId = a.PersonId, ValidFrom = now });
            await db.SaveChangesAsync();
        }));
        await Assert.ThrowsAsync<DbUpdateException>(() => _f.WithDb(async (db, _) =>
        {
            var p = await db.Persons.AsNoTracking().FirstAsync(x => x.Id == a.PersonId);
            db.Persons.Add(new Person { Id = Guid.CreateVersion7(), FullName = "Kopya", NationalIdEncrypted = "x", NationalIdHash = Guid.NewGuid().ToString("N"), Phone = p.Phone, CreatedAt = now });
            await db.SaveChangesAsync();
        }));
    }

    [DbFact]
    public async Task Create_staff_user_assigns_roles_and_list_masks_tc()
    {
        var owner = _f.ClientFor((await _f.CreateUser(["system-owner"])).UserId);
        var tc = ApiFactory.NewTc();
        var cashierId = await _f.RoleId("waterman"); // mali olmayan rol (kasiyer mali roldür: yalnızca yönetim kurulu atar)
        var r = await owner.PostAsJsonAsync("/api/users", new { fullName = "Yeni Personel", nationalId = tc, phone = ApiFactory.NewPhone(), roleIds = new[] { cashierId } });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var users = await Json(await owner.GetAsync("/api/users?search=Yeni Personel&pageSize=100"));
        var mine = users.GetProperty("items").EnumerateArray().First(u => u.GetProperty("maskedNationalId").GetString() == tc[..3] + "******" + tc[9..]);
        Assert.Equal("NotActivated", mine.GetProperty("status").GetString());
        Assert.Equal("Sucu", mine.GetProperty("roles")[0].GetProperty("name").GetString());
        Assert.DoesNotContain(tc, users.GetRawText());
    }

    [DbFact]
    public async Task Audit_visibility_system_owner_technical_only_board_all_and_owner_has_no_financial_permission()
    {
        var owner = _f.ClientFor((await _f.CreateUser(["system-owner"])).UserId);
        var board = _f.ClientFor((await _f.CreateUser(["board"])).UserId);
        var accountant = _f.ClientFor((await _f.CreateUser(["accounting"])).UserId);
        await accountant.PostAsJsonAsync("/api/households", NewHouseholdBody(ApiFactory.NewMemberNo(), ApiFactory.NewTc(), ApiFactory.NewPhone()));

        var ownerLogs = await Json(await owner.GetAsync("/api/audit-logs?pageSize=100"));
        Assert.DoesNotContain(ownerLogs.GetProperty("items").EnumerateArray(), i => i.GetProperty("operation").GetString() == "CreateHouseholdCommand");
        var boardLogs = await Json(await board.GetAsync("/api/audit-logs?operation=CreateHouseholdCommand&pageSize=5"));
        Assert.NotEmpty(boardLogs.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.GetAsync("/api/audit-logs")).StatusCode);

        var perms = (await Json(await owner.GetAsync("/api/me"))).GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToList();
        Assert.DoesNotContain(perms, PermissionCatalog.IsFinancial);
    }

    // ---- Kurulum ----
    [DbFact]
    public async Task Bootstrap_creates_first_system_owner_from_configuration_when_none_exists()
    {
        var ssRole = await _f.RoleId("system-owner");
        var saved = await _f.WithDb((db, _) => db.UserRoles.AsNoTracking().Where(ur => ur.RoleId == ssRole).ToListAsync());
        await _f.WithDb((db, _) => db.UserRoles.Where(ur => ur.RoleId == ssRole).ExecuteDeleteAsync());
        var tc = ApiFactory.NewTc();
        var started = DateTimeOffset.UtcNow.AddSeconds(-1);
        try
        {
            await using var boot = new ApiFactory(new()
            {
                ["Bootstrap:SystemOwner:FullName"] = "Kurulum Sahibi", ["Bootstrap:SystemOwner:NationalId"] = tc, ["Bootstrap:SystemOwner:Phone"] = ApiFactory.NewPhone(),
            });
            boot.CreateClient();
            await _f.WithDb(async (db, p) =>
            {
                var person = await db.Persons.SingleAsync(x => x.NationalIdHash == p.Hash(tc));
                var user = await db.Users.SingleAsync(u => u.PersonId == person.Id);
                Assert.Equal(UserStatus.NotActivated, user.Status);
                Assert.True(await db.UserRoles.AnyAsync(ur => ur.UserId == user.Id && ur.RoleId == ssRole));
                var log = await db.AuditLogs.SingleAsync(a => a.Operation == "IlkSistemSahibiKurulumu" && a.OccurredAt >= started);
                Assert.Null(log.ActorUserId);
                Assert.Equal("kurulum yapılandırmasıyla", log.Note);
                Assert.DoesNotContain(tc, log.Changes);
            });

            var tc2 = ApiFactory.NewTc();
            await using var again = new ApiFactory(new()
            {
                ["Bootstrap:SystemOwner:FullName"] = "İkinci", ["Bootstrap:SystemOwner:NationalId"] = tc2, ["Bootstrap:SystemOwner:Phone"] = ApiFactory.NewPhone(),
            });
            again.CreateClient();
            Assert.Equal(0, await _f.WithDb((db, p) => db.Persons.CountAsync(x => x.NationalIdHash == p.Hash(tc2))));
        }
        finally
        {
            await _f.WithDb(async (db, _) =>
            {
                foreach (var ur in saved)
                    if (!await db.UserRoles.AnyAsync(x => x.UserId == ur.UserId && x.RoleId == ur.RoleId))
                        db.UserRoles.Add(new UserRole { UserId = ur.UserId, RoleId = ur.RoleId, AssignedAt = ur.AssignedAt });
                await db.SaveChangesAsync();
            });
        }
    }
}
