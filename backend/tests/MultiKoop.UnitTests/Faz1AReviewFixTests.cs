using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Access.Services;
using MultiKoop.Api.Modules.Households.Import;
using Npgsql;

namespace MultiKoop.UnitTests;

public class SystemOwnerRuleTests
{
    private static Role Owner() => new() { Id = Guid.NewGuid(), Key = RoleSeed.SystemOwnerKey, Name = "Sistem sahibi", ForbidsFinancialPermissions = true };

    [Fact]
    public void Whitelist_rejects_non_financial_permission_outside_document_column()
    {
        var ex = Assert.Throws<ApiException>(() => RoleRules.EnsurePermissionsAllowed(Owner(), [Perm.Users.Manage, Perm.Households.Manage]));
        Assert.Equal(400, ex.StatusCode);
        Assert.Throws<ApiException>(() => RoleRules.EnsurePermissionsAllowed(Owner(), [Perm.Milk.Create]));
        RoleRules.EnsurePermissionsAllowed(Owner(), RoleSeed.SystemOwnerAllowedPermissions);
    }

    [Fact]
    public void Core_permissions_cannot_be_removed_from_system_owner_role()
    {
        var ex = Assert.Throws<ApiException>(() => RoleRules.EnsureSystemOwnerCore(Owner(), [Perm.Users.Manage]));
        Assert.Equal(409, ex.StatusCode);
        RoleRules.EnsureSystemOwnerCore(Owner(), RoleSeed.SystemOwnerAllowedPermissions.ToList());
        RoleRules.EnsureSystemOwnerCore(new Role { Name = "Başka" }, []); // diğer roller etkilenmez
    }

    [Fact]
    public void Financial_role_is_decided_by_content_not_by_name()
    {
        Assert.True(RoleRules.IsFinancialRole([Perm.Households.View, Perm.Ledger.View]));
        Assert.False(RoleRules.IsFinancialRole([Perm.Households.View, Perm.Stock.Manage]));
        Assert.False(RoleRules.IsFinancialRole([]));
    }

    [Fact]
    public void User_cannot_hold_system_owner_and_financial_role_together()
    {
        var owner = new RoleInfo(Guid.NewGuid(), "system-owner", "SS", true, false);
        var fin = new RoleInfo(Guid.NewGuid(), "x", "Muhasebe", false, true);
        var plain = new RoleInfo(Guid.NewGuid(), "y", "Depocu", false, false);
        Assert.Equal(409, Assert.Throws<ApiException>(() => RoleRules.EnsureCompatible([owner, fin])).StatusCode);
        RoleRules.EnsureCompatible([owner, plain]);
        RoleRules.EnsureCompatible([fin, plain]);
    }
}

public class PermissionCacheRaceTests
{
    private sealed class Loader : IUserAccessLoader
    {
        public int Calls;
        public TaskCompletionSource<bool>? Gate;
        public TaskCompletionSource<bool> Started = new();
        public string Marker = "eski";
        public async Task<UserAccess?> Load(Guid userId, CancellationToken ct)
        {
            var call = Interlocked.Increment(ref Calls);
            var marker = Marker; // okuma anı
            if (call == 1 && Gate is not null) { Started.TrySetResult(true); await Gate.Task; }
            return new UserAccess(userId, Guid.NewGuid(), marker, UserStatus.Active, null, new HashSet<string>());
        }
        public Task<IReadOnlyList<Guid>> UserIdsOfRole(Guid roleId, CancellationToken ct) => Task.FromResult<IReadOnlyList<Guid>>([]);
        public Task<IReadOnlyList<Guid>> UserIdsOfPerson(Guid personId, CancellationToken ct) => Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    [Fact]
    public async Task Stale_load_overlapping_an_invalidation_is_not_cached()
    {
        using var mem = new MemoryCache(new MemoryCacheOptions());
        var loader = new Loader { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var cache = new PermissionCache(mem, loader);
        var id = Guid.NewGuid();

        var first = cache.GetAccess(id, default);        // eski veriyi okur, bekler
        await loader.Started.Task;
        loader.Marker = "yeni";                          // başka istek değişikliği commit etti
        cache.InvalidateUser(id);                        // ve önbelleği temizledi
        loader.Gate.SetResult(true);
        var result = await first;

        // Yeniden yüklendiği için bu istek de taze veriyi görür; en önemlisi: önbellekte eski değer KALMAZ.
        Assert.Equal("yeni", result!.FullName);
        Assert.Equal("yeni", (await cache.GetAccess(id, default))!.FullName);
    }

    [Fact]
    public async Task Without_overlap_value_is_cached()
    {
        using var mem = new MemoryCache(new MemoryCacheOptions());
        var loader = new Loader();
        var cache = new PermissionCache(mem, loader);
        var id = Guid.NewGuid();
        await cache.GetAccess(id, default);
        await cache.GetAccess(id, default);
        Assert.Equal(1, loader.Calls);
        cache.InvalidateUser(id);
        await cache.GetAccess(id, default);
        Assert.Equal(2, loader.Calls);
    }
}

public class KeyConfigurationTests
{
    private static string Key(char c) => Convert.ToBase64String(Enumerable.Repeat((byte)c, 32).ToArray());

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "t";
        public string ContentRootPath { get; set; } = ".";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static NationalIdProtector P(NationalIdOptions o) => new(Options.Create(o));

    [Fact]
    public void Encryption_and_hash_keys_must_differ()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => P(new() { EncryptionKey = Key('a'), HashKey = Key('a') }).Hash("10000000146"));
        Assert.Contains("farklı", ex.Message);
        Assert.Throws<InvalidOperationException>(() => P(new() { EncryptionKey = Key('a'), HashKey = Key('b'), KeyVersion = 2, RetiredKeys = new() { ["1"] = Key('b') } }).Hash("1"));
    }

    [Fact]
    public void Raised_key_version_requires_all_previous_versions_as_retired_keys()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => P(new() { EncryptionKey = Key('a'), HashKey = Key('b'), KeyVersion = 3, RetiredKeys = new() { ["1"] = Key('c') } }).Encrypt("1"));
        Assert.Contains("2", ex.Message);
        P(new() { EncryptionKey = Key('a'), HashKey = Key('b'), KeyVersion = 3, RetiredKeys = new() { ["1"] = Key('c'), ["2"] = Key('d') } }).Encrypt("1");
    }

    [Fact]
    public void Production_stops_on_missing_retired_key_with_clear_message()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["NationalId:EncryptionKey"] = Key('a'), ["NationalId:HashKey"] = Key('b'), ["Jwt:SigningKey"] = Key('c'), ["NationalId:KeyVersion"] = "2",
        }).Build();
        var ex = Assert.Throws<InvalidOperationException>(() => StartupGuards.EnsureSecurityConfiguration(config, new Env("Production")));
        Assert.Contains("RetiredKeys", ex.Message);
    }

    [Theory]
    [InlineData("NationalId:EncryptionKey")]
    [InlineData("NationalId:HashKey")]
    [InlineData("Jwt:SigningKey")]
    public void Production_rejects_known_development_keys(string which)
    {
        var d = new Dictionary<string, string?>
        {
            ["NationalId:EncryptionKey"] = Key('a'), ["NationalId:HashKey"] = Key('b'), ["Jwt:SigningKey"] = Key('c'),
        };
        d[which] = StartupGuards.KnownDevelopmentKeys[0];
        var ex = Assert.Throws<InvalidOperationException>(() =>
            StartupGuards.EnsureSecurityConfiguration(new ConfigurationBuilder().AddInMemoryCollection(d).Build(), new Env("Production")));
        Assert.Contains("GELİŞTİRME", ex.Message);
    }

    [Fact]
    public void Known_development_keys_match_appsettings_Development_json()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "MultiKoop.Api", "appsettings.Development.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.FullName, "src", "MultiKoop.Api", "appsettings.Development.json")));
        var values = new[]
        {
            doc.RootElement.GetProperty("NationalId").GetProperty("EncryptionKey").GetString(),
            doc.RootElement.GetProperty("NationalId").GetProperty("HashKey").GetString(),
            doc.RootElement.GetProperty("Jwt").GetProperty("SigningKey").GetString(),
        };
        Assert.Equal(values.Order(), StartupGuards.KnownDevelopmentKeys.Order());
    }
}

public class DatabaseErrorsTests
{
    private static PostgresException Pg(string sqlState, string? constraint) =>
        new("duplicate key", "ERROR", "ERROR", sqlState, detail: "Key (phone)=(+905551112233) already exists.", constraintName: constraint);

    [Theory]
    [InlineData("ix_households_member_no", "üye numarası")]
    [InlineData("ix_persons_phone", "telefon")]
    [InlineData("ix_persons_national_id_hash", "TC kimlik")]
    [InlineData("ux_household_responsibles_active_household", "aktif bir sorumlu")]
    [InlineData("ux_household_responsibles_active_person", "başka bir hanenin")]
    [InlineData("bilinmeyen_kisit", "çakışması")]
    public void Unique_violation_maps_to_409_with_generic_message_without_personal_data(string constraint, string expected)
    {
        var ex = new Microsoft.EntityFrameworkCore.DbUpdateException("x", Pg(PostgresErrorCodes.UniqueViolation, constraint));
        var api = DatabaseErrors.ToConflict(ex);
        Assert.NotNull(api);
        Assert.Equal((409, ApiErrorCodes.Conflict), (api.StatusCode, api.Code));
        Assert.Contains(expected, api.Message);
        Assert.DoesNotContain("5551112233", api.Message);
        var problem = ApiProblems.FromException(ex);
        Assert.Equal(409, problem.Status);
        Assert.DoesNotContain("5551112233", problem.Detail);
    }

    [Fact]
    public void Other_database_errors_stay_500()
    {
        var ex = new Microsoft.EntityFrameworkCore.DbUpdateException("x", Pg(PostgresErrorCodes.ForeignKeyViolation, "fk"));
        Assert.Null(DatabaseErrors.ToConflict(ex));
        Assert.Equal(500, ApiProblems.FromException(ex).Status);
    }
}

public class ImportInactiveUserTests
{
    [Fact]
    public void Existing_person_with_inactive_user_is_a_row_error()
    {
        var row = new ImportRowInput(2, "A1", "Ad Soyad", "10000000146", "5551112233", false);
        var person = new ExistingPersonInfo(Guid.NewGuid(), "h", "+905551112233", false, UserInactive: true);
        var plan = ImportPlanner.Plan([row], _ => "h", new Dictionary<string, ExistingHouseholdInfo>(),
            new Dictionary<string, ExistingPersonInfo> { ["h"] = person }, new Dictionary<string, ExistingPersonInfo>(), false);
        Assert.Equal(ImportAction.Error, plan[0].Action);
        Assert.Contains(ImportPlanner.InactiveUserMessage, plan[0].Errors);
    }
}

/// <summary>
/// Mimari kural: veriyi EF değişiklik takibini (ve dolayısıyla audit'i) atlayarak değiştiren API'ler yasak:
/// ExecuteUpdate/ExecuteDelete, ham SQL (ExecuteSql*, FromSql*, SqlQuery*). Tek istisna: advisory kilit dosyası (yalnızca pg_advisory_xact_lock).
/// Migration'lar taranmaz (şema/veri düzeltmesi bilinçli ve elle uygulanır). Testler (src dışı) taranmaz.
/// </summary>
public class AuditBypassArchitectureTests
{
    private static readonly string[] Forbidden = ["ExecuteUpdate", "ExecuteDelete", "ExecuteSql", "FromSql", "SqlQuery", "NpgsqlCommand", "CreateCommand", "DbCommand"];

    private static string SrcDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "MultiKoop.Api"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "src", "MultiKoop.Api");
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(SrcDir(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}"));

    [Fact]
    public void Source_never_changes_data_around_the_audit_trail()
    {
        var offenders = new List<string>();
        foreach (var file in SourceFiles())
        {
            if (Path.GetFileName(file) is "AdvisoryLocks.cs" or "QueueClaims.cs") continue;
            var text = File.ReadAllText(file);
            foreach (var word in Forbidden.Where(text.Contains))
                offenders.Add($"{Path.GetRelativePath(SrcDir(), file)}: {word}");
        }
        Assert.True(offenders.Count == 0, "Audit'i atlayan veri değiştirme: " + string.Join("; ", offenders));
    }

    [Fact]
    public void The_only_allowed_raw_sql_is_the_advisory_transaction_lock()
    {
        var file = SourceFiles().Single(f => Path.GetFileName(f) == "AdvisoryLocks.cs");
        var text = File.ReadAllText(file);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "ExecuteSql"));
        Assert.Contains("pg_advisory_xact_lock", text);
        Assert.DoesNotContain("UPDATE", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("INSERT", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Queue_claims_are_read_only_skip_locked_selects()
    {
        var file = SourceFiles().Single(f => Path.GetFileName(f) == "QueueClaims.cs");
        var text = File.ReadAllText(file);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(text, @"FromSql\(").Count);
        Assert.True(System.Text.RegularExpressions.Regex.Matches(text, "FOR UPDATE SKIP LOCKED").Count >= 2);
        Assert.DoesNotContain("ExecuteSql", text);
        Assert.DoesNotContain("ExecuteUpdate", text);
        Assert.DoesNotContain("ExecuteDelete", text);
        Assert.DoesNotContain("INSERT", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UPDATE SET", text, StringComparison.OrdinalIgnoreCase);
    }
}

public class SystemOwnerUnionRuleTests
{
    private static RoleInfo Owner() => new(Guid.NewGuid(), "system-owner", "SS", true, false, RoleSeed.SystemOwnerAllowedPermissions.ToList());
    private static RoleInfo Plain(params string[] codes) => new(Guid.NewGuid(), "x", "Sucu", false, RoleRules.IsFinancialRole(codes), codes);

    [Fact]
    public void System_owner_cannot_combine_with_role_that_exceeds_whitelist_even_when_not_financial()
    {
        var ex = Assert.Throws<ApiException>(() => RoleRules.EnsureCompatible([Owner(), Plain(Perm.Households.Manage, Perm.Water.Approve)]));
        Assert.Equal(409, ex.StatusCode);
        Assert.Contains(Perm.Households.Manage, ex.Message);
        Assert.Contains(Perm.Water.Approve, ex.Message);
    }

    [Fact]
    public void Union_inside_whitelist_is_fine_and_non_owners_are_unrestricted()
    {
        RoleRules.EnsureCompatible([Owner(), Plain(Perm.Audit.ViewTechnical, Perm.Users.Manage)]);
        RoleRules.EnsureCompatible([Plain(Perm.Households.Manage, Perm.Milk.CorrectAny), Plain(Perm.Water.Approve)]);
    }

    [Fact]
    public void OutsideWhitelist_lists_only_known_codes_outside()
    {
        Assert.Equal([Perm.Audit.View, Perm.Households.Import], RoleRules.OutsideWhitelist([Perm.Households.Import, Perm.Audit.View, Perm.Users.Manage, "Yok.Kod"]));
    }
}
