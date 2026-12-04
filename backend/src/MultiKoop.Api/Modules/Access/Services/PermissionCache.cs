using System.Collections.Concurrent;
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

/// <summary>Önbelleğin veri kaynağı (veritabanı). Önbellek mantığı (sürüm kontrolü) bundan ayrı test edilir.</summary>
public interface IUserAccessLoader
{
    Task<UserAccess?> Load(Guid userId, CancellationToken ct);
    Task<IReadOnlyList<Guid>> UserIdsOfRole(Guid roleId, CancellationToken ct);
    Task<IReadOnlyList<Guid>> UserIdsOfPerson(Guid personId, CancellationToken ct);
}

/// <summary>
/// Yükleme–temizleme yarışı: bir istek veritabanından (eski) izinleri okurken başka bir istek değişikliği commit edip önbelleği
/// temizlerse, eski veri önbelleğe yazılıp en fazla <see cref="SafetyExpiry"/> kadar kalabilirdi. Kullanıcı başına SÜRÜM sayacıyla
/// kapatılır: yükleme öncesi sürüm, önbelleğe yazma anındaki sürümden farklıysa değer önbelleğe YAZILMAZ (yeniden yüklenir).
/// </summary>
public sealed class PermissionCache(IMemoryCache cache, IUserAccessLoader loader) : IPermissionCache
{
    public static readonly TimeSpan SafetyExpiry = TimeSpan.FromMinutes(10);
    private const int MaxLoadAttempts = 3;

    private readonly ConcurrentDictionary<Guid, long> _versions = new();
    private readonly object _gate = new();
    private static string Key(Guid userId) => $"access:{userId:N}";

    private long VersionOf(Guid userId) => _versions.GetValueOrDefault(userId);

    public async Task<UserAccess?> GetAccess(Guid userId, CancellationToken ct)
    {
        if (cache.TryGetValue(Key(userId), out UserAccess? hit)) return hit;

        UserAccess? loaded = null;
        for (var attempt = 0; attempt < MaxLoadAttempts; attempt++)
        {
            var before = VersionOf(userId);
            loaded = await loader.Load(userId, ct);
            lock (_gate) // sürüm kontrolü + Set, temizlemeyle (InvalidateUser) atomik olmalı
            {
                if (VersionOf(userId) == before)
                {
                    if (loaded is not null) cache.Set(Key(userId), loaded, SafetyExpiry);
                    return loaded;
                }
            }
            // Yükleme sırasında bu kullanıcı için değişiklik commit edildi: okunan veri eski olabilir; önbelleğe yazma, yeniden yükle.
        }
        // Sürekli değişiyor: bu isteğe son okunan değer döner, ÖNBELLEĞE YAZILMAZ (sonraki istek taze yükler).
        return loaded;
    }

    public void InvalidateUser(Guid userId)
    {
        lock (_gate)
        {
            _versions.AddOrUpdate(userId, 1, static (_, v) => v + 1);
            cache.Remove(Key(userId));
        }
    }

    public async Task InvalidateRole(Guid roleId, CancellationToken ct)
    {
        foreach (var id in await loader.UserIdsOfRole(roleId, ct)) InvalidateUser(id);
    }

    public async Task InvalidatePerson(Guid personId, CancellationToken ct)
    {
        foreach (var id in await loader.UserIdsOfPerson(personId, ct)) InvalidateUser(id);
    }
}

public sealed class UserAccessLoader(IServiceScopeFactory scopes) : IUserAccessLoader
{
    public async Task<IReadOnlyList<Guid>> UserIdsOfRole(Guid roleId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.UserRoles.Where(r => r.RoleId == roleId).Select(r => r.UserId).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> UserIdsOfPerson(Guid personId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Users.Where(u => u.PersonId == personId).Select(u => u.Id).ToListAsync(ct);
    }

    public async Task<UserAccess?> Load(Guid userId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.PersonId, u.Status, u.Person.FullName, u.TokenVersion }).FirstOrDefaultAsync(ct);
        if (user is null) return null;

        var codes = await db.UserRoles.Where(ur => ur.UserId == userId)
            .Join(db.RolePermissions, ur => ur.RoleId, rp => rp.RoleId, (_, rp) => rp.PermissionCode)
            .Distinct().ToListAsync(ct);
        var permissions = codes.Where(PermissionCatalog.Exists).ToHashSet(StringComparer.Ordinal);

        // Not (bu fazda bilinçli): hane PASİF olsa da aktif sorumlunun "kendi hanesi" (👤) erişimi sürer; davranış README'de belirtilmiştir.
        var householdId = await db.HouseholdResponsibles
            .Where(r => r.PersonId == user.PersonId && r.ValidTo == null)
            .Select(r => (Guid?)r.HouseholdId).FirstOrDefaultAsync(ct);
        if (householdId is not null)
            permissions.UnionWith(PermissionCatalog.HouseholdResponsibleBaseline);

        return new UserAccess(user.Id, user.PersonId, user.FullName, user.Status, householdId, permissions, user.TokenVersion);
    }
}
