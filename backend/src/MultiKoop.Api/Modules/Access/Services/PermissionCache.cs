using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;

namespace MultiKoop.Api.Modules.Access.Services;

/// <summary>
/// İzinlerin sunucu önbelleği. Her istekte izinler buradan okunur; rol izni, kullanıcı rolü, kullanıcı durumu ya da hane
/// sorumluluğu değişince ilgili kullanıcının girdisi temizlenir (komut başarıyla commit edildikten SONRA; bkz. IPostCommitActions).
/// Mutlak süre yalnızca güvenlik ağıdır.
/// </summary>
public interface IPermissionCache
{
    Task<UserAccess?> GetAccess(Guid userId, CancellationToken ct);
    void InvalidateUser(Guid userId);
    /// <summary>Role sahip tüm kullanıcıların önbelleğini temizler.</summary>
    Task InvalidateRole(Guid roleId, CancellationToken ct);
    /// <summary>Kişiye bağlı kullanıcının önbelleğini temizler (hane sorumluluğu değişimi).</summary>
    Task InvalidatePerson(Guid personId, CancellationToken ct);
}

public sealed class PermissionCache(IMemoryCache cache, IServiceScopeFactory scopes) : IPermissionCache
{
    private static readonly TimeSpan SafetyExpiry = TimeSpan.FromMinutes(10);
    private static string Key(Guid userId) => $"access:{userId:N}";

    public async Task<UserAccess?> GetAccess(Guid userId, CancellationToken ct)
    {
        if (cache.TryGetValue(Key(userId), out UserAccess? hit)) return hit;
        var loaded = await Load(userId, ct);
        if (loaded is not null) cache.Set(Key(userId), loaded, SafetyExpiry);
        return loaded;
    }

    public void InvalidateUser(Guid userId) => cache.Remove(Key(userId));

    public async Task InvalidateRole(Guid roleId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var id in await db.UserRoles.Where(r => r.RoleId == roleId).Select(r => r.UserId).ToListAsync(ct))
            InvalidateUser(id);
    }

    public async Task InvalidatePerson(Guid personId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var id in await db.Users.Where(u => u.PersonId == personId).Select(u => u.Id).ToListAsync(ct))
            InvalidateUser(id);
    }

    private async Task<UserAccess?> Load(Guid userId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.PersonId, u.Status, u.Person.FullName }).FirstOrDefaultAsync(ct);
        if (user is null) return null;

        var codes = await db.UserRoles.Where(ur => ur.UserId == userId)
            .Join(db.RolePermissions, ur => ur.RoleId, rp => rp.RoleId, (_, rp) => rp.PermissionCode)
            .Distinct().ToListAsync(ct);
        var permissions = codes.Where(PermissionCatalog.Exists).ToHashSet(StringComparer.Ordinal);

        var householdId = await db.HouseholdResponsibles
            .Where(r => r.PersonId == user.PersonId && r.ValidTo == null)
            .Select(r => (Guid?)r.HouseholdId).FirstOrDefaultAsync(ct);
        if (householdId is not null)
            permissions.UnionWith(PermissionCatalog.HouseholdResponsibleBaseline);

        return new UserAccess(user.Id, user.PersonId, user.FullName, user.Status, householdId, permissions);
    }
}
