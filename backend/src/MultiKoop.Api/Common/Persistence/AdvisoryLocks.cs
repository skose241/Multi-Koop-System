using Microsoft.EntityFrameworkCore;

namespace MultiKoop.Api.Common.Persistence;

/// <summary>
/// PostgreSQL işlem-düzeyi (transaction) advisory kilitleri: değişmezleri (örn. "son aktif sistem sahibi") eşzamanlı isteklere
/// karşı korumak için. Kilit transaction bitince (commit/rollback) kendiliğinden bırakılır.
/// Not: ham SQL çalıştıran TEK yer burasıdır (mimari test bu dosyayı ve yalnızca bu SQL'i izin listesine alır).
/// </summary>
public static class AdvisoryLocks
{
    /// <summary>Rol/kullanıcı-rol/rol izni değişiklikleri ve kullanıcı pasifleştirme: tek kilit altında serileşir.</summary>
    public const long RoleMutations = 7_301_001;

    public static async Task Acquire(AppDbContext db, long key, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Advisory kilit yalnızca açık bir transaction içinde alınabilir.");
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", ct);
    }
}
