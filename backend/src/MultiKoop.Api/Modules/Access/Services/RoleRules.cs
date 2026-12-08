using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Permissions;

namespace MultiKoop.Api.Modules.Access.Services;

/// <summary>Kural denetimi için rolün özeti. <see cref="IsFinancial"/> ad'a değil İÇERİĞE bakar (çalışma zamanında hesaplanır).</summary>
public sealed record RoleInfo(Guid Id, string Key, string Name, bool IsSystemOwner, bool IsFinancial, IReadOnlyCollection<string>? PermissionCodes = null)
{
    public IReadOnlyCollection<string> Codes => PermissionCodes ?? [];
    public AuditRoleRef ToAudit() => new(Id, Key, Name, IsFinancial);
}

/// <summary>
/// Rol kuralları (saf; veritabanından bağımsız, birim testle korunur). Belge: Alınan Kararlar 2, 5, 7.
/// </summary>
public static class RoleRules
{
    /// <summary>Sistem sahibi rolü: seed anahtarı ya da "mali izin yasaklı" bayrağı (veriyle de yakalanır).</summary>
    public static bool IsSystemOwnerRole(Role role) => role.Key == RoleSeed.SystemOwnerKey || role.ForbidsFinancialPermissions;

    /// <summary>Mali rol = en az bir mali izin içeren rol.</summary>
    public static bool IsFinancialRole(IEnumerable<string> permissionCodes) => permissionCodes.Any(PermissionCatalog.IsFinancial);

    public static RoleInfo Describe(Role role, IEnumerable<string> permissionCodes) =>
        new(role.Id, role.Key, role.Name, IsSystemOwnerRole(role), IsFinancialRole(permissionCodes), permissionCodes.ToList());

    /// <summary>
    /// Rol paketi kuralları: kodlar katalogda olmalı; sistem sahibi rolüne mali izin eklenemez ve yalnızca beyaz listedeki
    /// (belgedeki SS sütunu) izinler eklenebilir.
    /// </summary>
    public static void EnsurePermissionsAllowed(Role role, IEnumerable<string> codes)
    {
        var systemOwner = IsSystemOwnerRole(role);
        foreach (var code in codes)
        {
            if (!PermissionCatalog.Exists(code))
                throw new ApiException(ApiErrorCodes.BadRequest, $"Bilinmeyen izin kodu: {code}");
            if (!systemOwner) continue;
            if (PermissionCatalog.IsFinancial(code))
                throw new ApiException(ApiErrorCodes.BadRequest,
                    $"'{role.Name}' rolüne mali izin eklenemez ({code}).", StatusCodes.Status400BadRequest);
            if (!RoleSeed.SystemOwnerAllowedPermissions.Contains(code))
                throw new ApiException(ApiErrorCodes.BadRequest,
                    $"'{role.Name}' rolüne bu izin eklenemez ({code}); yalnızca sistem sahibi için tanımlı izinler eklenebilir.",
                    StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>Kullanıcı/rol yönetimi izinleri sistem sahibi rolünden çıkarılamaz (sistem yönetilemez hâle gelmesin).</summary>
    public static void EnsureSystemOwnerCore(Role role, IReadOnlyCollection<string> codes)
    {
        if (!IsSystemOwnerRole(role)) return;
        var missing = RoleSeed.SystemOwnerCorePermissions.Where(c => !codes.Contains(c)).ToList();
        if (missing.Count > 0)
            throw new ApiException(ApiErrorCodes.Conflict,
                $"'{role.Name}' rolünden kullanıcı ve rol yönetimi izinleri çıkarılamaz ({string.Join(", ", missing)}).",
                StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// Bir kullanıcının rolleri arasında hem sistem sahibi hem mali rol olamaz (kim yaparsa yapsın).
    /// </summary>
    public static void EnsureCompatible(IReadOnlyCollection<RoleInfo> userRoles)
    {
        if (!userRoles.Any(r => r.IsSystemOwner)) return;
        if (userRoles.Any(r => r.IsFinancial))
            throw new ApiException(ApiErrorCodes.Conflict,
                "Sistem sahibi rolüne sahip bir kullanıcıya mali rol atanamaz; mali rolü olan kullanıcıya da sistem sahibi rolü verilemez.",
                StatusCodes.Status409Conflict);

        // Karar 9: SS'li kullanıcının TÜM rollerinin izin birleşimi beyaz listenin içinde kalmalı.
        var outside = OutsideWhitelist(userRoles.SelectMany(r => r.Codes));
        if (outside.Count > 0)
            throw new ApiException(ApiErrorCodes.Conflict,
                "Sistem sahibi rolüne sahip bir kullanıcının rollerinin toplamı sistem sahibi izin listesini aşamaz; " +
                $"şu izinler listenin dışında: {string.Join(", ", outside)}. Bu izinleri içeren rol bu kullanıcıya atanamaz.",
                StatusCodes.Status409Conflict);
    }

    /// <summary>Katalogdaki, SS beyaz listesinin DIŞINDA kalan izin kodları (sıralı, tekil).</summary>
    public static List<string> OutsideWhitelist(IEnumerable<string> codes) =>
        codes.Where(c => PermissionCatalog.Exists(c) && !RoleSeed.SystemOwnerAllowedPermissions.Contains(c)).Distinct().Order(StringComparer.Ordinal).ToList();
}

/// <summary>
/// Rol/kullanıcı yönetimi için veritabanı destekli kontroller ve eşzamanlılık kilidi. Handler'lar tek transaction içinde
/// (AuditRecorder) çalıştığından advisory kilit commit'e kadar tutulur.
/// </summary>
public sealed class RoleAdministration(AppDbContext db, ICurrentUser me)
{
    /// <summary>Rol/kullanıcı-rol değişikliklerini serileştirir. İlk iş olarak çağrılmalı (sonraki okumalar kilit sonrası görülür).</summary>
    public Task Lock(CancellationToken ct) => AdvisoryLocks.Acquire(db, AdvisoryLocks.RoleMutations, ct);

    public static ApiException Forbidden(string message) => new(ApiErrorCodes.Forbidden, message, StatusCodes.Status403Forbidden);

    /// <summary>Mali rol işlemi yalnızca mali rol iznine (YK), mali olmayan rol işlemi Users.Manage iznine bağlıdır.</summary>
    public void EnsureCanAssign(RoleInfo role)
    {
        if (role.IsFinancial)
        {
            if (!me.HasPermission(Perm.Users.FinancialRolesManage))
                throw Forbidden($"'{role.Name}' mali bir roldür; mali rol atama/kaldırma yetkisi gerekir.");
        }
        else if (!me.HasPermission(Perm.Users.Manage))
            throw Forbidden("Rol atamak/kaldırmak için kullanıcı yönetimi yetkisi gerekir.");
    }

    public async Task<RoleInfo> LoadRole(Guid roleId, CancellationToken ct) =>
        (await LoadRoles([roleId], ct)).FirstOrDefault()
        ?? throw new ApiException(ApiErrorCodes.NotFound, "Rol bulunamadı.", StatusCodes.Status404NotFound);

    public async Task<List<RoleInfo>> LoadRoles(IReadOnlyCollection<Guid> roleIds, CancellationToken ct)
    {
        var rows = await db.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id))
            .Select(r => new { Role = r, Codes = r.Permissions.Select(p => p.PermissionCode).ToList() }).ToListAsync(ct);
        return rows.Select(x => RoleRules.Describe(x.Role, x.Codes)).ToList();
    }

    public async Task<List<RoleInfo>> RolesOfUser(Guid userId, CancellationToken ct)
    {
        var ids = await db.UserRoles.Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).ToListAsync(ct);
        return await LoadRoles(ids, ct);
    }

    /// <summary>Verilen rollerin hangilerinin mali olduğu (kimlik kümesi); mali = katalogda mali işaretli en az bir izin.</summary>
    public async Task<HashSet<Guid>> FinancialRoleIds(IReadOnlyCollection<Guid> roleIds, CancellationToken ct)
    {
        var rows = await db.RolePermissions.AsNoTracking().Where(p => roleIds.Contains(p.RoleId))
            .Select(p => new { p.RoleId, p.PermissionCode }).ToListAsync(ct);
        return rows.Where(r => PermissionCatalog.IsFinancial(r.PermissionCode)).Select(r => r.RoleId).ToHashSet();
    }

    private Task<List<Guid>> SystemOwnerRoleIds(CancellationToken ct) =>
        db.Roles.Where(r => r.Key == RoleSeed.SystemOwnerKey || r.ForbidsFinancialPermissions).Select(r => r.Id).ToListAsync(ct);

    /// <summary>Bu role sahip kullanıcılardan en az biri sistem sahibi rolüne de sahip mi?</summary>
    public async Task<bool> AnyHolderIsSystemOwner(Guid roleId, CancellationToken ct)
    {
        var owners = await SystemOwnerRoleIds(ct);
        return await db.UserRoles.AnyAsync(ur => ur.RoleId == roleId
            && db.UserRoles.Any(o => o.UserId == ur.UserId && owners.Contains(o.RoleId)), ct);
    }

    /// <summary>
    /// Son aktif sistem sahibi korunur: hedef kullanıcı AKTİF bir sistem sahibiyse ve onun dışında aktif sistem sahibi yoksa 409.
    /// Yalnızca aktif kullanıcılar sayılır. <see cref="Lock"/> alındıktan sonra çağrılmalı (eşzamanlı iki kaldırma birlikte geçemez).
    /// </summary>
    public async Task EnsureNotLastActiveSystemOwner(Guid targetUserId, CancellationToken ct)
    {
        var owners = await SystemOwnerRoleIds(ct);
        var targetIsActiveOwner = await db.Users.AnyAsync(u => u.Id == targetUserId && u.Status == UserStatus.Active
            && db.UserRoles.Any(ur => ur.UserId == u.Id && owners.Contains(ur.RoleId)), ct);
        if (!targetIsActiveOwner) return;

        var otherActiveOwner = await db.Users.AnyAsync(u => u.Id != targetUserId && u.Status == UserStatus.Active
            && db.UserRoles.Any(ur => ur.UserId == u.Id && owners.Contains(ur.RoleId)), ct);
        if (!otherActiveOwner)
            throw new ApiException(ApiErrorCodes.Conflict,
                "Sistemdeki son aktif sistem sahibinin rolü kaldırılamaz ve hesabı pasifleştirilemez.", StatusCodes.Status409Conflict);
    }
}
