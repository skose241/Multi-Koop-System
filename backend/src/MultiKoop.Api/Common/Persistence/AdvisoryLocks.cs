using Microsoft.EntityFrameworkCore;

namespace MultiKoop.Api.Common.Persistence;

/// <summary>
/// PostgreSQL işlem-düzeyi (transaction) advisory kilitleri: değişmezleri (örn. "son aktif sistem sahibi") eşzamanlı isteklere
/// karşı korumak için. Kilit transaction bitince (commit/rollback) kendiliğinden bırakılır.
/// Not: ham SQL çalıştıran TEK yer burasıdır (mimari test bu dosyayı ve yalnızca bu SQL'i izin listesine alır).
/// </summary>
public static class AdvisoryLocks
{
    // TEK SABİT KİLİT SIRASI (deadlock'u önler; her işlem kilitleri yalnızca bu sırayla ve yalnızca ihtiyaç duyduklarını alır):
    //   1. "settlement|dönem" (hakediş hazırlama/onay)
    //   2. LedgerBulk (toplu defter yazımı: açılış bakiyesi, devir)
    //   3. PeriodCreation (dönem oluşturma)
    //   4. "payout|hane" (hanenin ödeme ve ters kayıtları)
    //   5. kayıt anahtarı ("ledger|..." / "reverse|...")
    //   6. dönem satırı (veritabanı satır kilidi: dönemi kapatan onay ya da ekleme tetikleyicisinin paylaşımlı kilidi)
    // Yeni kilit eklerken bu sıraya uyun.
    /// <summary>Rol/kullanıcı-rol/rol izni değişiklikleri ve kullanıcı pasifleştirme: tek kilit altında serileşir.</summary>
    public const long RoleMutations = 7_301_001;

    /// <summary>Dönem oluşturma: dönemler ardışık ve çakışmasız oluşur; aynı anda tek oluşturucu.</summary>
    public const long PeriodCreation = 7_301_002;

    /// <summary>Toplu defter yazımı (açılış bakiyesi, devir): yazımlar tek kilit altında serileşir.</summary>
    public const long LedgerBulk = 7_301_003;

    /// <summary>Metinden kararlı 64 bit kilit anahtarı (örn. "ledger|Milk|id|MilkEarning|0"): aynı anahtar aynı kilidi verir; çakışma yalnızca serileşme demektir.</summary>
    public static long KeyFor(string text)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text));
        // Küçük sabit anahtarlarla (yukarıdaki) karışmasın diye üst bit kümesi: yalnızca pozitif, büyük değerler.
        return (BitConverter.ToInt64(hash, 0) & long.MaxValue) | (1L << 40);
    }

    public static async Task Acquire(AppDbContext db, long key, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Advisory kilit yalnızca açık bir transaction içinde alınabilir.");
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", ct);
    }
}
