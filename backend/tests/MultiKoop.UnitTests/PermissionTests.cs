using System.Reflection;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Access.Services;

namespace MultiKoop.UnitTests;

public class PermissionDocTests
{
    private static string DocPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "roller-ve-izinler.md"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "docs", "roller-ve-izinler.md");
    }

    // Sütun sırası belgedeki başlıkla aynı: Hane, Kas, Su, Süt, Mak, Dep, Muh, YK, Vet, SS.
    private static readonly string?[] ColumnRoleKeys =
        [null, "cashier", "waterman", "milk-collector", "machine-operator", "warehouse", "accounting", "board", "veterinarian", "system-owner"];

    private sealed record DocRow(string Name, string[] Cells);

    private static List<DocRow> ParseRows()
    {
        var rows = new List<DocRow>();
        foreach (var raw in File.ReadAllLines(DocPath()))
        {
            var line = raw.Trim();
            if (!line.StartsWith('|')) continue;
            var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells.Length != 11 || cells[0] == "İzin" || cells[0].StartsWith("---")) continue;
            rows.Add(new DocRow(System.Text.RegularExpressions.Regex.Replace(cells[0].Replace("*", ""), @"\s*[¹²³⁴]+$", ""), cells[1..]));
        }
        return rows;
    }

    private static PermissionScope? ScopeOf(string cell) =>
        cell.Contains("👤") ? PermissionScope.Own
        : cell.Contains('✅') ? (cell.Contains('¹') || cell.Contains('²') ? PermissionScope.Limited : PermissionScope.All)
        : null;

    [Fact]
    public void Document_has_the_expected_number_of_matrix_rows() => Assert.Equal(48, ParseRows().Count);

    [Fact]
    public void Every_catalog_row_exists_in_document_and_vice_versa()
    {
        var docRows = ParseRows().Select(r => r.Name).ToHashSet();
        var catalogRows = PermissionCatalog.Definitions.Select(p => p.DocRow).ToHashSet();
        Assert.Empty(docRows.Except(catalogRows));
        Assert.Empty(catalogRows.Except(docRows));
    }

    [Fact]
    public void Seed_role_packages_match_document_matrix_exactly()
    {
        var expected = ColumnRoleKeys.Where(k => k is not null).ToDictionary(k => k!, _ => new HashSet<string>());
        var expectedHane = new HashSet<string>();

        foreach (var row in ParseRows())
        {
            var defs = PermissionCatalog.Definitions.Where(p => p.DocRow == row.Name).ToList();
            for (var i = 0; i < 10; i++)
            {
                if (ScopeOf(row.Cells[i]) is not { } scope) continue;
                var def = Assert.Single(defs, d => d.Scope == scope);
                (i == 0 ? expectedHane : expected[ColumnRoleKeys[i]!]).Add(def.Code);
            }
        }

        foreach (var role in RoleSeed.Roles)
            Assert.Equal(expected[role.Key].Order(), role.Permissions.Order());
        Assert.Equal(expected.Keys.Order(), RoleSeed.Roles.Select(r => r.Key).Order());

        // "Hane" sütunu: rolsüz, aktif hane sorumlusuna verilen izinler.
        Assert.Equal(expectedHane.Order(), PermissionCatalog.HouseholdResponsibleBaseline.Order());
    }

    [Fact]
    public void System_owner_whitelist_equals_document_SS_column_and_contains_core_permissions()
    {
        var fromDoc = new HashSet<string>();
        foreach (var row in ParseRows())
            if (ScopeOf(row.Cells[9]) is { } scope)
                fromDoc.Add(Assert.Single(PermissionCatalog.Definitions, d => d.DocRow == row.Name && d.Scope == scope).Code);
        Assert.Equal(fromDoc.Order(), RoleSeed.SystemOwnerAllowedPermissions.Order());
        Assert.All(RoleSeed.SystemOwnerCorePermissions, c => Assert.Contains(c, RoleSeed.SystemOwnerAllowedPermissions));
        Assert.DoesNotContain(RoleSeed.SystemOwnerAllowedPermissions, PermissionCatalog.IsFinancial);
        // Karar 6: hane yönetimi yalnızca muhasebe
        Assert.DoesNotContain(Perm.Households.Manage, fromDoc);
        Assert.DoesNotContain(Perm.Households.Import, fromDoc);
    }

    [Fact]
    public void Financial_role_permissions_are_themselves_financial_and_only_board_holds_them()
    {
        foreach (var code in new[] { Perm.Users.FinancialRolesManage, Perm.Roles.FinancialPermissionsManage })
        {
            Assert.True(PermissionCatalog.IsFinancial(code));
            Assert.Equal(["board"], RoleSeed.Roles.Where(r => r.Permissions.Contains(code)).Select(r => r.Key).ToArray());
        }
    }

    [Fact]
    public void Catalog_codes_are_unique_english_and_names_are_unique()
    {
        var defs = PermissionCatalog.Definitions;
        Assert.Equal(defs.Count, defs.Select(d => d.Code).Distinct().Count());
        Assert.Equal(defs.Count, defs.Select(d => d.Name).Distinct().Count());
        Assert.All(defs, d => Assert.Matches(@"^[A-Za-z]+(\.[A-Za-z]+)+$", d.Code));
    }

    [Fact]
    public void Perm_constants_all_exist_in_catalog_and_cover_it()
    {
        var constants = new List<string>();
        void Collect(Type t)
        {
            constants.AddRange(t.GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!));
            foreach (var n in t.GetNestedTypes()) Collect(n);
        }
        Collect(typeof(Perm));
        Assert.Equal(PermissionCatalog.Definitions.Select(d => d.Code).Order(), constants.Order());
    }

    [Fact]
    public void System_owner_seed_has_no_financial_permission()
    {
        var ss = RoleSeed.Roles.Single(r => r.Key == RoleSeed.SystemOwnerKey);
        Assert.True(ss.ForbidsFinancial);
        Assert.DoesNotContain(ss.Permissions, PermissionCatalog.IsFinancial);
    }

    [Fact]
    public void Own_scope_permissions_are_household_responsible_baseline()
    {
        Assert.All(PermissionCatalog.Definitions.Where(d => d.Scope == PermissionScope.Own), d => Assert.True(d.ForHouseholdResponsible));
        Assert.All(PermissionCatalog.Definitions.Where(d => d.Scope == PermissionScope.Own), d => Assert.EndsWith(".Own", d.Code));
    }
}

public class RoleRulesTests
{
    private static Role SystemOwner() => new() { Name = "Sistem sahibi", ForbidsFinancialPermissions = true };

    [Theory]
    [InlineData(Perm.Ledger.View)]
    [InlineData(Perm.Prices.Manage)]
    [InlineData(Perm.Settlement.Approve)]
    [InlineData(Perm.Advance.Approve)]
    [InlineData(Perm.Reports.View)]
    public void System_owner_role_rejects_every_financial_permission(string code)
    {
        Assert.True(PermissionCatalog.IsFinancial(code));
        var ex = Assert.Throws<ApiException>(() => RoleRules.EnsurePermissionsAllowed(SystemOwner(), [Perm.Users.Manage, code]));
        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("mali izin", ex.Message);
    }

    [Fact]
    public void System_owner_role_accepts_non_financial_permissions() =>
        RoleRules.EnsurePermissionsAllowed(SystemOwner(), [Perm.Users.Manage, Perm.Roles.Manage, Perm.Audit.ViewTechnical]);

    [Fact]
    public void Ordinary_role_may_hold_financial_permissions() =>
        RoleRules.EnsurePermissionsAllowed(new Role { Name = "Muhasebe" }, [Perm.Ledger.View]);

    [Fact]
    public void Unknown_permission_code_is_rejected() =>
        Assert.Throws<ApiException>(() => RoleRules.EnsurePermissionsAllowed(new Role { Name = "X" }, ["Nope.Nothing"]));
}

public class HandlerAccessDeclarationTests
{
    private static IEnumerable<Type> RequestTypes() =>
        typeof(Program).Assembly.GetTypes()
            .Where(t => !t.ContainsGenericParameters && (t is { IsClass: true, IsAbstract: false } || t.IsValueType))
            .Where(t => t.GetInterfaces().Any(i => i.IsGenericType &&
                (i.GetGenericTypeDefinition() == typeof(ICommand<>) || i.GetGenericTypeDefinition() == typeof(IQuery<>))));

    private static IEnumerable<Type> HandledRequestTypes() =>
        typeof(Program).Assembly.GetTypes()
            .SelectMany(t => t.GetInterfaces())
            .Where(i => i.IsGenericType && (i.GetGenericTypeDefinition() == typeof(ICommandHandler<,>) || i.GetGenericTypeDefinition() == typeof(IQueryHandler<,>)))
            .Select(i => i.GetGenericArguments()[0]).Where(t => !t.ContainsGenericParameters).Distinct();

    [Fact]
    public void Every_command_and_query_declares_its_access()
    {
        var types = RequestTypes().Concat(HandledRequestTypes()).Distinct().ToList();
        Assert.True(types.Count > 15);
        var undeclared = types.Where(t => AccessRequirements.For(t).Kind == AccessKind.Undeclared).Select(t => t.Name).ToList();
        Assert.True(undeclared.Count == 0, "İzin bildirmeyen komut/sorgu: " + string.Join(", ", undeclared));
    }

    [Fact]
    public void Declared_permissions_exist_in_catalog()
    {
        foreach (var t in RequestTypes())
        {
            var req = AccessRequirements.For(t);
            if (req.Kind != AccessKind.Permission) continue;
            Assert.NotEmpty(req.AnyOf);
            Assert.All(req.AnyOf, c => Assert.True(PermissionCatalog.Exists(c), $"{t.Name}: katalogda olmayan izin {c}"));
        }
    }

    [Fact]
    public void Anonymous_requests_are_only_explicitly_listed_ones()
    {
        var anonymous = RequestTypes().Where(t => AccessRequirements.For(t).Kind == AccessKind.Anonymous).Select(t => t.Name).ToList();
        Assert.Equal(["GetHealthQuery", "LoginCommand", "LogoutCommand", "RefreshTokenCommand", "RequestOtpCommand", "SetPinWithOtpCommand"], anonymous.Order().ToList()); // Faz 1B giriş akışları (bilinçli)
    }

    // ---- Decorator davranışı ----
    [AnonymousAccess] private sealed record Open : IQuery<int>;
    private sealed record Undeclared : IQuery<int>;
    [AuthenticatedOnly] private sealed record AnyUser : IQuery<int>;
    [RequirePermission("A", "B")] private sealed record NeedsAorB : IQuery<int>;

    private sealed class Inner<T> : IQueryHandler<T, int> where T : IQuery<int>
    {
        public int Calls;
        public Task<int> Handle(T query, CancellationToken ct) { Calls++; return Task.FromResult(1); }
    }

    private static Task<int> Run<T>(T request, FakeUser user, out Inner<T> inner) where T : IQuery<int>
    {
        inner = new Inner<T>();
        return new AuthorizationQueryHandlerDecorator<T, int>(inner, user).Handle(request, default);
    }

    [Fact]
    public async Task Undeclared_request_is_denied_by_default_with_403()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => Run(new Undeclared(), new FakeUser(true, "A"), out _));
        Assert.Equal((403, ApiErrorCodes.Forbidden), (ex.StatusCode, ex.Code));
    }

    [Fact]
    public async Task Unauthenticated_gets_401_even_for_undeclared_or_permissioned_requests()
    {
        foreach (var run in new Func<Task<int>>[]
                 { () => Run(new Undeclared(), new FakeUser(), out _), () => Run(new NeedsAorB(), new FakeUser(), out _), () => Run(new AnyUser(), new FakeUser(), out _) })
        {
            var ex = await Assert.ThrowsAsync<ApiException>(run);
            Assert.Equal((401, ApiErrorCodes.Unauthorized), (ex.StatusCode, ex.Code));
        }
    }

    [Fact]
    public async Task Missing_permission_is_403_and_handler_not_called()
    {
        var task = Run(new NeedsAorB(), new FakeUser(true, "C"), out var inner);
        var ex = await Assert.ThrowsAsync<ApiException>(() => task);
        Assert.Equal((403, ApiErrorCodes.Forbidden), (ex.StatusCode, ex.Code));
        Assert.Equal(0, inner.Calls);
    }

    [Fact]
    public async Task Any_of_listed_permissions_is_enough_and_anonymous_and_authenticated_only_pass()
    {
        Assert.Equal(1, await Run(new NeedsAorB(), new FakeUser(true, "B"), out _));
        Assert.Equal(1, await Run(new AnyUser(), new FakeUser(true), out _));
        Assert.Equal(1, await Run(new Open(), new FakeUser(), out _));
    }
}

public class AuditOperationLabelTests
{
    [Fact]
    public void Every_command_type_and_technical_operation_has_a_turkish_label()
    {
        var commands = typeof(MultiKoop.Api.Modules.Access.Features.AuditOperationLabels).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(MultiKoop.Api.Common.Cqrs.ICommand<>)))
            .Select(t => t.Name).ToList();
        Assert.NotEmpty(commands);
        var missing = commands.Where(c => !MultiKoop.Api.Modules.Access.Features.AuditOperationLabels.All.ContainsKey(c)).ToList();
        Assert.True(missing.Count == 0, "Etiketsiz komut(lar): " + string.Join(", ", missing) + " (AuditOperationLabels'a ekleyin).");
        var unlabeledTechnical = MultiKoop.Api.Modules.Access.Features.TechnicalOperations.Names
            .Where(n => !MultiKoop.Api.Modules.Access.Features.AuditOperationLabels.All.ContainsKey(n)).ToList();
        Assert.True(unlabeledTechnical.Count == 0, "Etiketsiz teknik işlem(ler): " + string.Join(", ", unlabeledTechnical));
        Assert.All(MultiKoop.Api.Modules.Access.Features.AuditOperationLabels.All.Values, l => Assert.False(string.IsNullOrWhiteSpace(l)));
    }

    [Fact]
    public void Hand_written_system_and_security_operation_names_are_labelled_too()
    {
        var labels = MultiKoop.Api.Modules.Access.Features.AuditOperationLabels.All;
        Assert.All(MultiKoop.Api.Modules.Access.Features.SystemAuditOperations.All, n => Assert.True(labels.ContainsKey(n), n));
        Assert.All(MultiKoop.Api.Modules.Auth.Services.SecurityEvents.All, n => Assert.True(labels.ContainsKey(n), n));
        // Sabitlerin hepsi All listesinde (yeni sabit eklenip listeye unutulmasın)
        var consts = typeof(MultiKoop.Api.Modules.Access.Features.SystemAuditOperations).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.Equal(consts.Order(), MultiKoop.Api.Modules.Access.Features.SystemAuditOperations.All.Order());
        var secConsts = typeof(MultiKoop.Api.Modules.Auth.Services.SecurityEvents).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.Equal(secConsts.Order(), MultiKoop.Api.Modules.Auth.Services.SecurityEvents.All.Order());
    }
}
