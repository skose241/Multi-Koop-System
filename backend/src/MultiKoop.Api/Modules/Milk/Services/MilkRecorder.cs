using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Services;
using MultiKoop.Api.Modules.Milk.Domain;
using MultiKoop.Api.Modules.Notifications;
using MultiKoop.Api.Modules.Prices.Services;

namespace MultiKoop.Api.Modules.Milk.Services;

/// <param name="MeasuredAt">İstemcinin ölçüm zamanı; boşsa sunucu zamanı.</param>
public sealed record MilkRecordInput(
    Guid ClientId, Guid HouseholdId, DateOnly CollectionDate, MilkSession Session, decimal Kg,
    DateTimeOffset? MeasuredAt, MilkSource Source, string? DeviceReadingId);

/// <param name="RecordedByMe">Mevcut kaydı çağıran kullanıcı mı girdi (başka toplayıcının adı çakışma yanıtında verilmez).</param>
public sealed record ExistingMilkRecordInfo(Guid Id, DateOnly CollectionDate, MilkSession Session, decimal Kg, DateTimeOffset RecordedAt, bool RecordedByMe);

public enum MilkItemOutcome { Created, AlreadyExisted, Conflict, Error }

/// <summary>Toplu gönderimde bir kaydın sonucu (kısmi başarı: her kayıt ayrı sonuçlanır).</summary>
public sealed record MilkItemResult(
    Guid ClientId, MilkItemOutcome Outcome, MilkRecord? Record, string? ErrorCode, string? Message, ExistingMilkRecordInfo? Existing);

public sealed record MilkCorrectionResult(MilkRecord Record, decimal OldKg, decimal NewKg);

/// <summary>
/// Süt kaydı ve düzeltmesinin TEK çekirdeği (tekli uç, toplu uç ve demo seed bunu kullanır). Açık bir transaction ister
/// (komutlar zaten audit transaction'ındadır). Kilit sırası <c>AdvisoryLocks.cs</c> başında: dönem -> süt hücresi -> defter.
/// </summary>
public interface IMilkRecorder
{
    /// <summary>Tek kayıt: idempotent (aynı UUID + aynı veri = mevcut kayıt; farklı veri = 409). Hata ApiException olarak çıkar.</summary>
    Task<(MilkRecord Record, bool AlreadyExisted)> Record(MilkRecordInput input, Guid collectorUserId, CancellationToken ct);

    /// <summary>Toplu kayıt: her öğe savepoint içinde işlenir; kötü bir öğe diğerlerini düşürmez.</summary>
    Task<IReadOnlyList<MilkItemResult>> RecordMany(IReadOnlyList<MilkRecordInput> inputs, Guid collectorUserId, CancellationToken ct);

    /// <summary>Düzeltme: yetki kuralı + dönem + cari hesapta ters kayıt ve yeni revizyon.</summary>
    Task<MilkCorrectionResult> Correct(Guid recordId, decimal newKg, string reason, CancellationToken ct);
}

internal sealed class MilkRecorder(
    AppDbContext db, ILedger ledger, IPeriodService periods, IPriceCatalog prices, ICurrentUser user, TimeProvider time,
    IOptions<MilkOptions> options, IAuditCollector auditCollector, ILogger<MilkRecorder> logger) : IMilkRecorder
{
    public const string MilkPriceCode = "milk";

    public static string CellLockText(Guid householdId, DateOnly date, MilkSession session) => $"milk|{householdId}|{date:yyyy-MM-dd}|{session}";

    public async Task<(MilkRecord Record, bool AlreadyExisted)> Record(MilkRecordInput i, Guid collectorUserId, CancellationToken ct)
    {
        RequireTransaction();
        var now = time.GetUtcNow();
        Validate(i, now);

        // Hızlı yol (kilitsiz): aynı istemci UUID'si daha önce yazılmışsa idempotent yanıt.
        var byClient = await db.MilkRecords.AsNoTracking().FirstOrDefaultAsync(r => r.ClientId == i.ClientId, ct);
        if (byClient is not null) return (Repeat(byClient, i, collectorUserId), true);

        // Geriye dönük sınır: idempotent tekrardan SONRA (yanıtı kaybolan eski kaydın tekrarı her zaman AlreadyExisted döner), yeni kayıt kesinleşince.
        // Yalnızca oturumlu toplayıcı için (CorrectAny sahibi muaf; kullanıcısız sistem işleri, örn. demo seed, muaf).
        if (user.UserId is not null && !user.HasPermission(Perm.Milk.CorrectAny)
            && !MilkBackdateRules.IsAllowed(i.CollectionDate, TurkeyTime.ToLocalDate(now), options.Value.MaxBackdateDays))
            throw new ApiException(ApiErrorCodes.MilkBackdateLimit, MilkBackdateRules.Message(options.Value.MaxBackdateDays), StatusCodes.Status403Forbidden);

        // Kilit sırası: dönem (oluşturma kilidi gerekirse) -> süt hücresi kilidi -> defter.
        var period = await periods.EnsureForDate(i.CollectionDate, ct);
        if (period.Status != PeriodStatus.Open) throw PeriodClosed();
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.KeyFor(CellLockText(i.HouseholdId, i.CollectionDate, i.Session)), ct);

        // Kilit altında yeniden kontrol: yarışı kaybeden burada 409 alır.
        byClient = await db.MilkRecords.AsNoTracking().FirstOrDefaultAsync(r => r.ClientId == i.ClientId, ct);
        if (byClient is not null) return (Repeat(byClient, i, collectorUserId), true);
        var cell = await db.MilkRecords.AsNoTracking().FirstOrDefaultAsync(
            r => r.HouseholdId == i.HouseholdId && r.CollectionDate == i.CollectionDate && r.Session == i.Session, ct);
        if (cell is not null)
            throw new ApiException(ApiErrorCodes.MilkRecordExists,
                $"Bu hane için {i.CollectionDate:dd.MM.yyyy} {MilkSessions.Label(i.Session)} süt kaydı zaten var; değişiklik düzeltme ile yapılır.",
                StatusCodes.Status409Conflict) { Extensions = ExistingExtension(cell, collectorUserId) };

        var household = await db.Households.AsNoTracking().Where(h => h.Id == i.HouseholdId).Select(h => new { h.Status }).FirstOrDefaultAsync(ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Hane bulunamadı.", StatusCodes.Status404NotFound);
        if (household.Status != HouseholdStatus.Active)
            throw new ApiException(ApiErrorCodes.Conflict, "Hane pasif; süt kaydı girilemez.", StatusCodes.Status409Conflict);

        // Fiyat yoksa kayıt REDDEDİLİR (sessizce ödenmemiş süt kalmasın; fiyat girilince tekrar gönderilir).
        var ledgerTime = MilkSessions.LedgerTime(i.CollectionDate, i.Session);
        var price = await prices.GetPriceAt(MilkPriceCode, ledgerTime, ct)
            ?? throw new ApiException(ApiErrorCodes.PriceNotDefined,
                $"{i.CollectionDate:dd.MM.yyyy} için süt fiyatı tanımlı değil; muhasebe fiyatı girmeden kayıt yapılamaz.", StatusCodes.Status409Conflict);
        if (Money.LineAmount(i.Kg, price) <= 0)
            throw new ApiException(ApiErrorCodes.BadRequest, "Miktar çok küçük: tutar kuruşa yuvarlandığında sıfır oluyor.");

        var onRoute = await db.MilkRouteHouseholds.AnyAsync(rh => rh.HouseholdId == i.HouseholdId
            && db.MilkRoutes.Any(r => r.Id == rh.RouteId && r.IsActive)
            && db.MilkRouteCollectors.Any(c => c.RouteId == rh.RouteId && c.UserId == collectorUserId), ct);

        var record = new MilkRecord
        {
            Id = Guid.CreateVersion7(), ClientId = i.ClientId, HouseholdId = i.HouseholdId, CollectionDate = i.CollectionDate, Session = i.Session,
            ReadKg = i.Kg, Source = i.Source, DeviceReadingId = i.Source == MilkSource.Device ? i.DeviceReadingId : null,
            Revision = 0, CollectorUserId = collectorUserId, IsOffRoute = !onRoute && !(user.UserId is not null && user.HasPermission(Perm.Milk.CorrectAny)), MeasuredAt = (i.MeasuredAt ?? now).ToUniversalTime(), CreatedAt = now,
        };
        db.MilkRecords.Add(record);
        // Cari yansıma: süt alacağı (Credit), kg, işlem anındaki fiyat snapshot'ı. Aynı SaveChanges'te yazılır.
        await ledger.Append(LedgerAppendRequest.ForQuantity(i.HouseholdId, LedgerDirection.Credit, LedgerCategory.MilkEarning, LedgerUnit.Kg, i.Kg, price,
            LedgerSources.Milk, record.Id, 0, $"Süt {i.CollectionDate:dd.MM.yyyy} {MilkSessions.LabelCapital(i.Session)}", ledgerTime), ct);
        return (record, false);
    }

    public async Task<IReadOnlyList<MilkItemResult>> RecordMany(IReadOnlyList<MilkRecordInput> inputs, Guid collectorUserId, CancellationToken ct)
    {
        RequireTransaction();
        var now = time.GetUtcNow();
        var results = new MilkItemResult?[inputs.Count];
        var runnable = new List<int>();
        for (var n = 0; n < inputs.Count; n++)
        {
            try { Validate(inputs[n], now); runnable.Add(n); }
            catch (ApiException ex) { results[n] = Failed(inputs[n], ex); }
        }

        // 1) Dönemleri işin başında hazırla (dönem oluşturma kilidi: sıra 3). Hazırlanamayan/kapalı dönemdeki öğe burada ELENMEZ:
        //    Record aynı hatayı kendi savepoint'inde verir; böylece idempotent tekrar (zaten yazılmış kayıt) ve geriye dönük sınır
        //    hatası, dönem hatasından önce doğru sonucu alır.
        foreach (var date in runnable.Select(n => inputs[n].CollectionDate).Distinct().Order().ToList())
        {
            try { await periods.EnsureForDate(date, ct); }
            catch (ApiException) { /* öğe bazında Record içinde yeniden denenir ve orada raporlanır */ }
        }

        // 2) Tüm süt hücre kilitleri BİRDEN ve SIRALI alınır (iki toplu istek ters sırayla kilitleyip kilitlenmesin; sıra 4).
        var lockKeys = runnable.Select(n => AdvisoryLocks.KeyFor(CellLockText(inputs[n].HouseholdId, inputs[n].CollectionDate, inputs[n].Session)))
            .Distinct().Order().ToList();
        foreach (var key in lockKeys) await AdvisoryLocks.Acquire(db, key, ct);

        // 3) Her öğe kendi savepoint'inde: hata yalnızca o öğeyi geri alır.
        var tx = db.Database.CurrentTransaction!;
        foreach (var n in runnable)
        {
            var input = inputs[n];
            var savepoint = $"milk_item_{n}";
            var mark = auditCollector.Mark();
            await tx.CreateSavepointAsync(savepoint, ct);
            try
            {
                var (record, existed) = await Record(input, collectorUserId, ct);
                await tx.ReleaseSavepointAsync(savepoint, ct);
                results[n] = new MilkItemResult(input.ClientId, existed ? MilkItemOutcome.AlreadyExisted : MilkItemOutcome.Created, record, null, null, null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await tx.RollbackToSavepointAsync(savepoint, ct);
                db.ChangeTracker.Clear();
                auditCollector.TruncateTo(mark);
                var api = ex as ApiException ?? DatabaseErrors.ToConflict(ex);
                if (api is null)
                {
                    logger.LogError(ex, "Toplu süt kaydında beklenmeyen hata (öğe atlandı, diğerleri etkilenmedi).");
                    api = new ApiException(ApiErrorCodes.InternalError, "Bu kayıt işlenemedi; daha sonra tekrar deneyin.", StatusCodes.Status500InternalServerError);
                }
                results[n] = Failed(input, api);
            }
        }
        return results!;
    }

    public async Task<MilkCorrectionResult> Correct(Guid recordId, decimal newKg, string reason, CancellationToken ct)
    {
        RequireTransaction();
        var actor = user.UserId ?? throw new ApiException(ApiErrorCodes.Unauthorized, "Kimlik doğrulaması gerekli.", StatusCodes.Status401Unauthorized);
        var first = await db.MilkRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Id == recordId, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Süt kaydı bulunamadı.", StatusCodes.Status404NotFound);
        // Aynı hücrenin kaydı/düzeltmesi sırayla işlenir (düzeltme yarışı güvenli). Dönem zaten var: oluşturma kilidi istenmez.
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.KeyFor(CellLockText(first.HouseholdId, first.CollectionDate, first.Session)), ct);
        var record = await db.MilkRecords.FirstAsync(r => r.Id == recordId, ct); // kilitten SONRA taze okuma

        var now = time.GetUtcNow();
        var decision = MilkCorrectionRules.Evaluate(user.HasPermission(Perm.Milk.CorrectAny), user.HasPermission(Perm.Milk.CorrectOwn),
            actor, record.CollectorUserId, record.CollectionDate, record.CreatedAt, now, options.Value.MaxBackdateDays);
        if (decision != CorrectionDecision.Allowed)
            throw new ApiException(ApiErrorCodes.Forbidden, MilkCorrectionRules.Message(decision), StatusCodes.Status403Forbidden);

        reason = (reason ?? "").Trim();
        if (reason.Length is < 3 or > 300) throw new ApiException(ApiErrorCodes.BadRequest, "Düzeltme gerekçesi (3-300 karakter) zorunludur.");
        if (MilkQuantityRules.Validate(newKg, options.Value.MaxKgPerSession) is { } kgError) throw new ApiException(ApiErrorCodes.BadRequest, kgError);
        var oldKg = record.EffectiveKg;
        if (newKg == oldKg) throw new ApiException(ApiErrorCodes.BadRequest, "Yeni değer mevcut değerle aynı; düzeltme gerekmiyor.");

        var current = await db.LedgerEntries.AsNoTracking().FirstOrDefaultAsync(e =>
            e.SourceModule == LedgerSources.Milk && e.SourceRecordId == record.Id && e.Category == LedgerCategory.MilkEarning && e.SourceRevision == record.Revision, ct)
            ?? throw new ApiException(ApiErrorCodes.Conflict, "Bu süt kaydının cari hesap kaydı bulunamadı; düzeltme yapılamıyor.", StatusCodes.Status409Conflict);
        var period = await db.SettlementPeriods.AsNoTracking().FirstAsync(p => p.Id == current.PeriodId, ct);
        if (period.Status != PeriodStatus.Open) throw PeriodClosed(); // kapalı dönemde düzeltme yok

        // Fiyat: ilk kaydın snapshot'ı korunur (sonradan fiyat değişse de düzeltme aynı fiyatla).
        var price = current.UnitPrice ?? throw new InvalidOperationException("Süt cari kaydında birim fiyat yok.");
        if (Money.LineAmount(newKg, price) <= 0)
            throw new ApiException(ApiErrorCodes.BadRequest, "Miktar çok küçük: tutar kuruşa yuvarlandığında sıfır oluyor.");

        var revision = record.Revision + 1;
        await ledger.ReverseInSamePeriod(current.Id,
            $"Süt düzeltmesi ({MilkQuantityRules.FormatKg(oldKg)} → {MilkQuantityRules.FormatKg(newKg)} kg): {reason}", ct);
        await ledger.Append(LedgerAppendRequest.ForQuantity(record.HouseholdId, LedgerDirection.Credit, LedgerCategory.MilkEarning, LedgerUnit.Kg, newKg, price,
            LedgerSources.Milk, record.Id, revision, $"Süt {record.CollectionDate:dd.MM.yyyy} {MilkSessions.LabelCapital(record.Session)} (düzeltilmiş)", current.OccurredAt), ct);

        record.CorrectedKg = newKg;
        record.Revision = revision;
        record.LastCorrectedAt = now;
        db.MilkCorrections.Add(new MilkCorrection
        {
            Id = Guid.CreateVersion7(), MilkRecordId = record.Id, Revision = revision, OldKg = oldKg, NewKg = newKg,
            Reason = reason, CorrectedByUserId = actor, CorrectedAt = now,
        });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return new MilkCorrectionResult(record, oldKg, newKg);
    }

    // ---- yardımcılar ----

    private void Validate(MilkRecordInput i, DateTimeOffset now)
    {
        var o = options.Value;
        if (i.ClientId == Guid.Empty) throw new ApiException(ApiErrorCodes.BadRequest, "İstemci kimliği (UUID) gerekli.");
        if (i.HouseholdId == Guid.Empty) throw new ApiException(ApiErrorCodes.BadRequest, "Hane gerekli.");
        if (!Enum.IsDefined(i.Session)) throw new ApiException(ApiErrorCodes.BadRequest, "Sağım (sabah/akşam) geçersiz.");
        if (!Enum.IsDefined(i.Source)) throw new ApiException(ApiErrorCodes.BadRequest, "Kaynak (cihaz/elle) geçersiz.");
        if (MilkQuantityRules.Validate(i.Kg, o.MaxKgPerSession) is { } kgError) throw new ApiException(ApiErrorCodes.BadRequest, kgError);
        if (i.CollectionDate > TurkeyTime.ToLocalDate(now)) throw new ApiException(ApiErrorCodes.BadRequest, "Gelecek tarihli süt kaydı girilemez.");
        if (i.MeasuredAt is { } m && m > now.AddMinutes(o.ClockSkewMinutes)) throw new ApiException(ApiErrorCodes.BadRequest, "Ölçüm zamanı gelecekte olamaz.");
        if (i.Source == MilkSource.Device && string.IsNullOrWhiteSpace(i.DeviceReadingId))
            throw new ApiException(ApiErrorCodes.BadRequest, "Cihaz okumasında okuma kimliği (deviceReadingId) gerekli.");
        if (i.DeviceReadingId is { Length: > 100 }) throw new ApiException(ApiErrorCodes.BadRequest, "Okuma kimliği en fazla 100 karakter olabilir.");
    }

    /// <summary>Aynı UUID: aynı veri (hane, gün, sağım, OKUNAN değer) ise idempotent tekrar; farklıysa 409.</summary>
    private MilkRecord Repeat(MilkRecord existing, MilkRecordInput i, Guid callerUserId)
    {
        if (existing.HouseholdId == i.HouseholdId && existing.CollectionDate == i.CollectionDate && existing.Session == i.Session && existing.ReadKg == i.Kg)
            return existing;
        throw new ApiException(ApiErrorCodes.ClientIdReused, "Bu istemci kimliği farklı bir süt kaydı için kullanılmış; yeni bir kimlikle gönderin.",
            StatusCodes.Status409Conflict) { Extensions = ExistingExtension(existing, callerUserId) };
    }

    private static IReadOnlyDictionary<string, object?> ExistingExtension(MilkRecord r, Guid callerUserId) => new Dictionary<string, object?>
    {
        ["existingRecord"] = new ExistingMilkRecordInfo(r.Id, r.CollectionDate, r.Session, r.EffectiveKg, r.CreatedAt, r.CollectorUserId == callerUserId),
    };

    private MilkItemResult Failed(MilkRecordInput i, ApiException ex)
    {
        var conflict = ex.Code is ApiErrorCodes.MilkRecordExists or ApiErrorCodes.ClientIdReused;
        var existing = conflict ? ex.Extensions?.GetValueOrDefault("existingRecord") as ExistingMilkRecordInfo : null;
        return new MilkItemResult(i.ClientId, conflict ? MilkItemOutcome.Conflict : MilkItemOutcome.Error, null, ex.Code, ex.Message, existing);
    }

    private static ApiException PeriodClosed() =>
        new(ApiErrorCodes.PeriodClosed, "Bu tarihin dönemi kilitli; süt kaydı girilemez ya da düzeltilemez.", StatusCodes.Status409Conflict);

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Süt kaydı yalnızca açık bir transaction içinde yazılır (komut/audit transaction'ı).");
    }
}
