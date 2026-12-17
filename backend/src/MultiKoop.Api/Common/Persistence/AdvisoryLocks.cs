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
    //   0. MilkRoutes (güzergah değişiklikleri; başka kilitle BİRLİKTE alınmaz)
    //   0a. "advance|avans" (Faz 6: avans onay/red/iptal/ödeme/süre dolumu; avans işlemi ilk kilidini alır), ardından
    //   0b. CashDesk (tek fiziksel kasa: gün açma/kapama/elle hareket/avans ödemesi). Avans ödemesi: 0a -> dönem(3) -> 0b -> defter(6).
    //   0c. Rezervasyon (Faz 8): önce "reservation|rezervasyon" (onay/red/iptal/operatör/tamamlama/düzeltme/süre dolumu; talep açarken istemci UUID'si), sonra
    //      "resresource|kaynak" (talep/onay: çakışma ve ara süresi denetimi aynı kaynakta serileşir; iki kaynak gerekirse kimliğe göre SIRALI alınır).
    //      Ardından dönem hazırlama (3) -> defter (5-6) gelir (tamamlama/düzeltme). Kaynak kilidi tutulurken rezervasyon kilidi İSTENMEZ.
    //   1. "settlement|dönem" (hakediş hazırlama/onay)
    //   2. LedgerBulk (toplu defter yazımı: açılış bakiyesi, devir)
    //   3. PeriodCreation (dönem oluşturma)
    //   4. "milk|hane|gün|sağım" (süt kaydı/düzeltmesi; toplu gönderimde SIRALI ve işin başında hepsi birden alınır)
    //      "shopsale|istemciUUID" (veresiye satış girişi/iptali; dönem hazırlandıktan SONRA alınır)
    //   5. "payout|hane" (hanenin ödeme ve ters kayıtları)
    //   6. kayıt anahtarı ("ledger|..." / "reverse|...")
    //   7. dönem satırı (veritabanı satır kilidi: dönemi kapatan onay ya da ekleme tetikleyicisinin paylaşımlı kilidi)
    //   8. Veteriner (cari defterden bağımsız; defter/süt kilitleriyle BİRLİKTE ALINMAZ). İstek işleyicileri işlem başına tek kilit alır:
    //      "vet|veteriner|müşteri" (müşteri/hane bazında ödeme, işlem düzeltme ve iptal sıraya girer), "vetreq|veteriner|istek" (oluşturma idempotency).
    //      Hatırlatma işçisi: önce VetReminderRun, sonra (aday satırın) TEK müşteri kilidi; istek işleyicileri VetReminderRun almaz, bu yüzden
    //      sıra hep VetReminderRun -> müşteri kilididir (çıkmaz yok). Müşteri kilidi, işlem düzeltme (tarih değişimi) ile gönderimin yarışını önler.
    // Süt işleri: dönem(ler) önce hazırlanır (3), sonra süt kilidi/kilitleri (4), en sonda defter (5-7). Süt kilidi alındıktan sonra
    // dönem oluşturma kilidi İSTENMEZ (süt düzeltmesi ters kaydı orijinal dönemine yazar; dönem zaten vardır).
    // Yeni kilit eklerken bu sıraya uyun.
    /// <summary>Avans talebi bazında serileşme: onay/red/iptal/ödeme/süre dolumu aynı avans için sırayla işlenir (çift ödeme ve ödeme/süre dolumu yarışı). Sıra 0a.</summary>
    public static long Advance(Guid advanceId) => KeyFor($"advance|{advanceId}");

    /// <summary>Rezervasyon bazında serileşme (ya da talep açarken istemci UUID'si bazında): onay/red/iptal/operatör/tamamlama/düzeltme/süre dolumu sırayla işlenir. Sıra 0c.</summary>
    public static long Reservation(Guid reservationOrClientId) => KeyFor($"reservation|{reservationOrClientId}");

    /// <summary>Rezervasyon kaynağı (kuyu/makine) bazında serileşme: aynı kaynakta çakışma ve ara süresi denetimi eşzamanlı isteklerde delinmez. Sıra 0c (rezervasyon kilidinden sonra).</summary>
    public static long ReservationResource(Guid resourceId) => KeyFor($"resresource|{resourceId}");

    /// <summary>Tek fiziksel kasa: kasa günü açma/kapama, elle hareket ve avans ödemesi tek kilit altında serileşir (kapanış ile hareket yarışmaz). Sıra 0b.</summary>
    public const long CashDesk = 7_301_006;

    /// <summary>Veresiye satış (istemci UUID'si bazında): aynı satışın girişi/iptali sırayla işlenir. Sıra 4.</summary>
    public static long ShopSale(Guid clientId) => KeyFor($"shopsale|{clientId}");

    /// <summary>Güzergah tanımı/atama değişiklikleri: tek kilit altında serileşir (sıra 0; başka kilitle birlikte alınmaz).</summary>
    public const long MilkRoutes = 7_301_004;

    /// <summary>Veteriner müşterisi (hane ya da üye dışı müşteri) bazında serileşme: ödeme, işlem düzeltme/iptal. Sıra 8; başka kilitle birlikte alınmaz.</summary>
    public static long VetParty(Guid vetUserId, string partyKey) => KeyFor($"vet|{vetUserId}|{partyKey}");

    /// <summary>Veteriner işlem oluşturma isteği (istemci UUID'si) bazında serileşme: aynı istek iki kez yazılmaz. Sıra 8.</summary>
    public static long VetRequest(Guid vetUserId, Guid requestId) => KeyFor($"vetreq|{vetUserId}|{requestId}");

    /// <summary>Hatırlatma işçisi: birden çok API örneğinde aynı anda yalnızca biri hatırlatma gönderir. Sıra 8.</summary>
    public const long VetReminderRun = 7_301_005;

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
