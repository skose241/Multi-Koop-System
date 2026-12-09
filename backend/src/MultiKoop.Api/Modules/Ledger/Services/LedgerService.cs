using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.Api.Modules.Ledger.Services;

/// <summary><c>Settlement</c> yapılandırma bölümü.</summary>
public sealed class SettlementOptions
{
    public const string Section = "Settlement";
    /// <summary>Henüz kooperatif ayarı girilmemişse dönem başlangıç günü (1-28). Ayar yapıldıktan sonra veritabanındaki değer geçerlidir.</summary>
    public int DefaultPeriodStartDay { get; set; } = 1;
}

/// <param name="Amount">Pozitif, kuruş hassasiyetinde. Birim/miktar/fiyat verilirse tutar yuvarla(miktar x fiyat) olmak ZORUNDADIR.</param>
/// <param name="SourceRecordId">Kaynak modüldeki kaydın kimliği; kaynak modül + kayıt + kategori + revizyon tekildir (idempotency).</param>
/// <param name="SourceRevision">Aynı kaynak kaydın düzeltilmiş yeni hali için artan revizyon (ilk kayıt 0).</param>
/// <param name="OccurredAt">İşlemin iş zamanı; boşsa şimdi. Kilitli döneme denk gelirse 409 <c>period_closed</c>.</param>
public sealed record LedgerAppendRequest(
    Guid HouseholdId, LedgerDirection Direction, LedgerCategory Category, decimal Amount,
    string SourceModule, Guid SourceRecordId, int SourceRevision = 0,
    LedgerUnit? Unit = null, decimal? Quantity = null, decimal? UnitPrice = null,
    string? Description = null, DateTimeOffset? OccurredAt = null, LedgerPaymentMethod? PaymentMethod = null)
{
    /// <summary>Miktar x birim fiyat satırı: tutar <see cref="Money.LineAmount"/> ile hesaplanır (tek yuvarlama kuralı).</summary>
    public static LedgerAppendRequest ForQuantity(
        Guid householdId, LedgerDirection direction, LedgerCategory category, LedgerUnit unit, decimal quantity, decimal unitPrice,
        string sourceModule, Guid sourceRecordId, int sourceRevision = 0, string? description = null, DateTimeOffset? occurredAt = null) =>
        new(householdId, direction, category, Money.LineAmount(quantity, unitPrice), sourceModule, sourceRecordId, sourceRevision,
            unit, quantity, unitPrice, description, occurredAt);
}

/// <param name="AlreadyExisted">Aynı kaynak kayıt daha önce yazılmıştı (idempotent tekrar); yeni satır eklenmedi.</param>
public sealed record LedgerAppendResult(Guid EntryId, bool AlreadyExisted);

/// <summary>
/// Cari hesap defterine yazma arayüzü: tüm modüller (süt, alışveriş, yem, su/makine...) borç/alacağı BURADAN yazar.
/// Açık bir transaction içinde çağrılır (komutlar zaten audit transaction'ındadır). Veteriner kayıtları deftere girmez.
/// </summary>
public interface ILedger
{
    /// <summary>Kayıt ekler; aynı kaynak anahtarı zaten varsa (aynı hane/yön/tutarla) mevcut kaydı döner, farklıysa 409.</summary>
    Task<LedgerAppendResult> Append(LedgerAppendRequest request, CancellationToken ct);

    /// <summary>Toplu ekleme (tek SaveChanges, tek toplu kilit): açılış bakiyesi ve devir kayıtları için.</summary>
    Task<IReadOnlyList<LedgerAppendResult>> AppendMany(IReadOnlyList<LedgerAppendRequest> requests, CancellationToken ct);

    /// <summary>
    /// Ters kayıt: orijinal kaydı yönü tersine çevirerek yeni bir kayıtla düzeltir. Orijinal kilitli dönemde olabilir;
    /// ters kayıt şimdiki (açık) döneme yazılır. Aynı kayıt iki kez ters çevrilemez; ters kayıt tekrar ters çevrilemez.
    /// </summary>
    Task<LedgerAppendResult> Reverse(Guid entryId, string reason, CancellationToken ct);

    /// <summary>
    /// Kaynak modülün KENDİ düzeltmesi için (örn. süt düzeltmesi): ters kayıt orijinalin DÖNEMİNE ve iş zamanına yazılır
    /// (şimdiki döneme değil; böylece düzeltilen dönemin hakedişi doğru kalır). Orijinalin dönemi kilitliyse 409 <c>period_closed</c>.
    /// Dönem oluşturma kilidi İSTENMEZ (orijinalin dönemi vardır); çağıran kaynak kilidini (AdvisoryLocks sırası) önceden almış olmalıdır.
    /// </summary>
    Task<LedgerAppendResult> ReverseInSamePeriod(Guid entryId, string reason, CancellationToken ct);
}

internal sealed class LedgerService(
    AppDbContext db, IPeriodService periods, ICurrentUser user, TimeProvider time) : ILedger
{
    public const string PeriodLockedSqlState = "MKP01";

    public async Task<LedgerAppendResult> Append(LedgerAppendRequest request, CancellationToken ct)
    {
        RequireTransaction();
        LedgerRequestRules.Validate(request);
        // Kilit sırası (AdvisoryLocks): dönem oluşturma kilidi anahtar kilidinden ÖNCE alınır.
        // İşlem zamanı BİR kez belirlenir ve AddOne'a aynen geçer (gece yarısı sınırında ikinci bir EnsureForDate farklı dönem kilidi isteyemez).
        request = request with { OccurredAt = OccurredAtOf(request) };
        await periods.EnsureForDate(TurkeyTime.ToLocalDate(request.OccurredAt!.Value), ct);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.KeyFor(KeyText(request)), ct);
        var result = await AddOne(request, new HashSet<string>(), ct);
        await Save(ct);
        return result;
    }

    public async Task<IReadOnlyList<LedgerAppendResult>> AppendMany(IReadOnlyList<LedgerAppendRequest> requests, CancellationToken ct)
    {
        RequireTransaction();
        foreach (var r in requests) LedgerRequestRules.Validate(r);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.LedgerBulk, ct);
        var seen = new HashSet<string>();
        var results = new List<LedgerAppendResult>(requests.Count);
        foreach (var r in requests) results.Add(await AddOne(r, seen, ct));
        await Save(ct);
        return results;
    }

    public async Task<LedgerAppendResult> Reverse(Guid entryId, string reason, CancellationToken ct)
    {
        RequireTransaction();
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw new ApiException(ApiErrorCodes.BadRequest, "Ters kayıt için gerekçe (en az 3 karakter) gerekli.");
        // Kilit sırası: dönem oluşturma -> hanenin ödeme kilidi -> kayıt anahtarı. Ters kayıt ile eşzamanlı ödeme sırayla işlenir
        // (ödemenin bakiye kontrolü ters kaydı görür).
        var householdId = await db.LedgerEntries.AsNoTracking().Where(e => e.Id == entryId).Select(e => (Guid?)e.HouseholdId).FirstOrDefaultAsync(ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Cari hesap kaydı bulunamadı.", StatusCodes.Status404NotFound);
        var now = time.GetUtcNow(); // tek an: dönem hazırlama ve ters kaydın zamanı aynı değerdir
        var period = await periods.EnsureForDate(TurkeyTime.ToLocalDate(now), ct);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.KeyFor($"payout|{householdId}"), ct);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.KeyFor($"reverse|{entryId}"), ct);

        var original = await db.LedgerEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == entryId, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Cari hesap kaydı bulunamadı.", StatusCodes.Status404NotFound);
        if (original.ReversesEntryId is not null)
            throw new ApiException(ApiErrorCodes.Conflict, "Bu bir ters kayıt; ters kayıt tekrar ters çevrilemez.", StatusCodes.Status409Conflict);
        if (original.Category == LedgerCategory.CarryOver)
            throw new ApiException(ApiErrorCodes.Conflict,
                "Dönem devir kaydı ters çevrilemez; hatalı devir önceki dönemin düzeltme kaydıyla giderilir.", StatusCodes.Status409Conflict);
        if (await db.LedgerEntries.AnyAsync(e => e.ReversesEntryId == entryId, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu kayıt zaten ters çevrilmiş.", StatusCodes.Status409Conflict);

        if (period.Status != PeriodStatus.Open) throw PeriodClosed();

        var entry = new LedgerEntry
        {
            Id = Guid.CreateVersion7(), HouseholdId = original.HouseholdId, PeriodId = period.Id, OccurredAt = now,
            Direction = original.Direction == LedgerDirection.Credit ? LedgerDirection.Debit : LedgerDirection.Credit,
            Category = original.Category, Amount = original.Amount, Unit = original.Unit, Quantity = original.Quantity, UnitPrice = original.UnitPrice, PaymentMethod = original.PaymentMethod,
            SourceModule = LedgerSources.Ledger, SourceRecordId = original.Id, SourceRevision = 0,
            Description = $"Ters kayıt: {reason.Trim()}",
            ActorUserId = user.UserId, OnBehalfOfHouseholdId = original.HouseholdId, ReversesEntryId = original.Id, CreatedAt = now,
        };
        db.LedgerEntries.Add(entry);
        await Save(ct);
        return new LedgerAppendResult(entry.Id, false);
    }

    public async Task<LedgerAppendResult> ReverseInSamePeriod(Guid entryId, string reason, CancellationToken ct)
    {
        RequireTransaction();
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw new ApiException(ApiErrorCodes.BadRequest, "Ters kayıt için gerekçe (en az 3 karakter) gerekli.");
        var householdId = await db.LedgerEntries.AsNoTracking().Where(e => e.Id == entryId).Select(e => (Guid?)e.HouseholdId).FirstOrDefaultAsync(ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Cari hesap kaydı bulunamadı.", StatusCodes.Status404NotFound);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.KeyFor($"payout|{householdId}"), ct);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.KeyFor($"reverse|{entryId}"), ct);

        var original = await db.LedgerEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == entryId, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Cari hesap kaydı bulunamadı.", StatusCodes.Status404NotFound);
        if (original.ReversesEntryId is not null)
            throw new ApiException(ApiErrorCodes.Conflict, "Bu bir ters kayıt; ters kayıt tekrar ters çevrilemez.", StatusCodes.Status409Conflict);
        if (original.Category == LedgerCategory.CarryOver)
            throw new ApiException(ApiErrorCodes.Conflict, "Dönem devir kaydı ters çevrilemez.", StatusCodes.Status409Conflict);
        if (await db.LedgerEntries.AnyAsync(e => e.ReversesEntryId == entryId, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu kayıt zaten ters çevrilmiş.", StatusCodes.Status409Conflict);
        var period = await db.SettlementPeriods.AsNoTracking().FirstAsync(p => p.Id == original.PeriodId, ct);
        if (period.Status != PeriodStatus.Open) throw PeriodClosed();

        var entry = new LedgerEntry
        {
            Id = Guid.CreateVersion7(), HouseholdId = original.HouseholdId, PeriodId = original.PeriodId, OccurredAt = original.OccurredAt,
            Direction = original.Direction == LedgerDirection.Credit ? LedgerDirection.Debit : LedgerDirection.Credit,
            Category = original.Category, Amount = original.Amount, Unit = original.Unit, Quantity = original.Quantity, UnitPrice = original.UnitPrice, PaymentMethod = original.PaymentMethod,
            SourceModule = LedgerSources.Ledger, SourceRecordId = original.Id, SourceRevision = 0,
            Description = $"Ters kayıt: {reason.Trim()}",
            ActorUserId = user.UserId, OnBehalfOfHouseholdId = original.HouseholdId, ReversesEntryId = original.Id, CreatedAt = time.GetUtcNow(),
        };
        db.LedgerEntries.Add(entry);
        await Save(ct);
        return new LedgerAppendResult(entry.Id, false);
    }

    private async Task<LedgerAppendResult> AddOne(LedgerAppendRequest r, HashSet<string> seenInBatch, CancellationToken ct)
    {
        var key = KeyText(r);
        if (!seenInBatch.Add(key)) throw new ApiException(ApiErrorCodes.BadRequest, "Aynı kaynak kayıt toplu istekte birden fazla kez geçiyor.");

        var existing = await db.LedgerEntries.AsNoTracking().FirstOrDefaultAsync(e =>
            e.SourceModule == r.SourceModule && e.SourceRecordId == r.SourceRecordId && e.Category == r.Category && e.SourceRevision == r.SourceRevision, ct);
        if (existing is not null)
        {
            if (existing.HouseholdId != r.HouseholdId || existing.Direction != r.Direction || existing.Amount != r.Amount)
                throw new ApiException(ApiErrorCodes.Conflict,
                    "Bu kaynak kayıt için defterde farklı bilgilerle bir kayıt zaten var; düzeltme ters kayıt ve yeni revizyonla yapılır.", StatusCodes.Status409Conflict);
            return new LedgerAppendResult(existing.Id, true);
        }

        if (!await db.Households.AnyAsync(h => h.Id == r.HouseholdId, ct))
            throw new ApiException(ApiErrorCodes.NotFound, "Hane bulunamadı.", StatusCodes.Status404NotFound);

        var now = time.GetUtcNow();
        var occurredAt = OccurredAtOf(r);
        var period = await periods.EnsureForDate(TurkeyTime.ToLocalDate(occurredAt), ct);
        if (period.Status != PeriodStatus.Open) throw PeriodClosed();

        var entry = new LedgerEntry
        {
            Id = Guid.CreateVersion7(), HouseholdId = r.HouseholdId, PeriodId = period.Id, OccurredAt = occurredAt.ToUniversalTime(),
            Direction = r.Direction, Category = r.Category, Amount = r.Amount, Unit = r.Unit, Quantity = r.Quantity, UnitPrice = r.UnitPrice,
            SourceModule = r.SourceModule, SourceRecordId = r.SourceRecordId, SourceRevision = r.SourceRevision,
            Description = r.Description?.Trim(), PaymentMethod = r.PaymentMethod, ActorUserId = user.UserId, OnBehalfOfHouseholdId = r.HouseholdId, CreatedAt = now,
        };
        db.LedgerEntries.Add(entry);
        return new LedgerAppendResult(entry.Id, false);
    }

    private DateTimeOffset OccurredAtOf(LedgerAppendRequest r)
    {
        var now = time.GetUtcNow();
        var at = r.OccurredAt ?? now;
        if (at > now.AddDays(1)) throw new ApiException(ApiErrorCodes.BadRequest, "İşlem zamanı gelecekte olamaz.");
        return at;
    }

    private static string KeyText(LedgerAppendRequest r) => $"ledger|{r.SourceModule}|{r.SourceRecordId}|{r.Category}|{r.SourceRevision}";

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("ILedger yalnızca açık bir transaction içinde kullanılır (komut/audit transaction'ı).");
    }

    private static ApiException PeriodClosed() =>
        new(ApiErrorCodes.PeriodClosed, "Bu tarihin dönemi kilitli; kayıt girilemez. Düzeltme yeni dönemde düzeltme kaydı olarak girilir.", StatusCodes.Status409Conflict);

    /// <summary>Kaydetme; veritabanı tetikleyicisinin "dönem kilitli" reddi (yarış durumunda son savunma) 409 <c>period_closed</c> olur.</summary>
    private async Task Save(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped)
        {
            throw mapped; // MKP01-MKP07 -> uygun 4xx (dönem kilitli: period_closed)
        }
    }
}

/// <summary>Defter satırı kuralları (saf; birim testle korunur).</summary>
public static class LedgerRequestRules
{
    public const decimal MaxAmount = 1_000_000_000_000m;
    public const decimal MaxQuantity = 1_000_000_000m;
    public const decimal MaxUnitPrice = 1_000_000m;

    public static void Validate(LedgerAppendRequest r)
    {
        if (!LedgerSources.All.Contains(r.SourceModule))
            throw new ApiException(ApiErrorCodes.BadRequest, $"'{r.SourceModule}' cari deftere yazabilen bir kaynak modül değil (veteriner kayıtları deftere girmez).");
        if (r.SourceRecordId == Guid.Empty) throw new ApiException(ApiErrorCodes.BadRequest, "Kaynak kayıt kimliği gerekli.");
        if (r.SourceRevision < 0) throw new ApiException(ApiErrorCodes.BadRequest, "Revizyon negatif olamaz.");
        if (r.Amount <= 0 || !Money.IsCents(r.Amount))
            throw new ApiException(ApiErrorCodes.BadRequest, "Tutar sıfırdan büyük ve en fazla kuruş (2 ondalık) hassasiyetinde olmalı.");
        if (r.Amount > MaxAmount) // numeric(18,2) taşmasın
            throw new ApiException(ApiErrorCodes.BadRequest, $"Tutar en fazla {MaxAmount:N0} olabilir.");
        if (r.Description is { Length: > 500 }) throw new ApiException(ApiErrorCodes.BadRequest, "Açıklama en fazla 500 karakter olabilir.");

        var any = r.Unit is not null || r.Quantity is not null || r.UnitPrice is not null;
        if (any)
        {
            if (r.Unit is null || r.Quantity is null || r.UnitPrice is null)
                throw new ApiException(ApiErrorCodes.BadRequest, "Birim, miktar ve birim fiyat birlikte verilmelidir.");
            if (r.Quantity <= 0 || r.UnitPrice < 0)
                throw new ApiException(ApiErrorCodes.BadRequest, "Miktar sıfırdan büyük, birim fiyat negatif olmayan bir değer olmalı.");
            if (Math.Round(r.Quantity.Value, 3) != r.Quantity.Value)
                throw new ApiException(ApiErrorCodes.BadRequest, "Miktar en fazla 3 ondalık basamaklı olmalı.");
            if (Math.Round(r.UnitPrice.Value, 4) != r.UnitPrice.Value)
                throw new ApiException(ApiErrorCodes.BadRequest, "Birim fiyat en fazla 4 ondalık basamaklı olmalı.");
            if (r.Quantity > MaxQuantity || r.UnitPrice > MaxUnitPrice)
                throw new ApiException(ApiErrorCodes.BadRequest, "Miktar ya da birim fiyat izin verilen üst sınırı aşıyor.");
            if (Money.LineAmount(r.Quantity.Value, r.UnitPrice.Value) != r.Amount)
                throw new ApiException(ApiErrorCodes.BadRequest, "Tutar, miktar x birim fiyat (kuruşa yuvarlanmış) ile uyuşmuyor.");
        }

        // Doğal yönler: modüller yönü karıştırmasın (ters yönlü düzeltme yalnızca Reverse ile).
        var ok = r.Category switch
        {
            LedgerCategory.MilkEarning => r.Direction == LedgerDirection.Credit,
            LedgerCategory.ModuleCharge or LedgerCategory.Payout => r.Direction == LedgerDirection.Debit,
            _ => true,
        };
        if (!ok) throw new ApiException(ApiErrorCodes.BadRequest, "Bu kayıt türü için yön geçersiz (süt alacak; kesinti ve ödeme borç yazılır).");
    }
}
