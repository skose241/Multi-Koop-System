using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Features;
using MultiKoop.Api.Modules.Milk.Domain;
using MultiKoop.Api.Modules.Milk.Services;

namespace MultiKoop.Api.Modules.Milk.Features;

/// <param name="Kg">Geçerli değer (düzeltilmişse düzeltilmiş, değilse okunan).</param>
/// <param name="ReadKg">Okunan değer; hiç değişmez.</param>
/// <param name="CollectorName">Kaydı giren toplayıcı; yalnızca süt kayıtlarını (tüm haneler) görebilenlere döner, çiftçiye null.</param>
public sealed record MilkRecordDto(
    Guid Id, Guid ClientId, Guid HouseholdId, string MemberNo, string HouseholdName, DateOnly CollectionDate, MilkSession Session,
    decimal ReadKg, decimal? CorrectedKg, decimal Kg, int Revision, MilkSource Source, bool IsOffRoute, string? CollectorName,
    DateTimeOffset MeasuredAt, DateTimeOffset CreatedAt, DateTimeOffset? LastCorrectedAt);

public sealed record RecordMilkResultDto(MilkRecordDto Record, bool AlreadyExisted);

/// <param name="Outcome">Created = yeni yazıldı; AlreadyExisted = aynı UUID + aynı veri (idempotent); Conflict = hücre dolu ya da UUID başka veriyle kullanılmış (409 karşılığı); Error = reddedildi (errorCode).</param>
public sealed record MilkBatchItemDto(
    Guid ClientId, MilkItemOutcome Outcome, MilkRecordDto? Record, string? ErrorCode, string? Message, ExistingMilkRecordInfo? ExistingRecord);

public sealed record MilkBatchResultDto(IReadOnlyList<MilkBatchItemDto> Results, int Created, int AlreadyExisted, int Conflicts, int Errors);

internal static class MilkMapper
{
    /// <param name="onlyCollectorUserId">Doluysa toplayıcı adı yalnızca bu kullanıcının girdiği kayıtlarda verilir (idempotent tekrarda başka toplayıcının adı sızmaz).</param>
    public static async Task<List<MilkRecordDto>> ToDtos(AppDbContext db, IReadOnlyList<MilkRecord> records, bool includeCollector, CancellationToken ct, Guid? onlyCollectorUserId = null)
    {
        var hIds = records.Select(r => r.HouseholdId).Distinct().ToList();
        var households = await db.Households.AsNoTracking().Where(h => hIds.Contains(h.Id)).Select(h => new { h.Id, h.MemberNo, h.DisplayName })
            .ToDictionaryAsync(h => h.Id, ct);
        var names = new Dictionary<Guid, string>();
        if (includeCollector)
        {
            var uIds = records.Select(r => r.CollectorUserId).Distinct().ToList();
            names = await db.Users.AsNoTracking().Where(u => uIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        }
        return records.Select(r => new MilkRecordDto(r.Id, r.ClientId, r.HouseholdId,
            households.GetValueOrDefault(r.HouseholdId)?.MemberNo ?? "", households.GetValueOrDefault(r.HouseholdId)?.DisplayName ?? "",
            r.CollectionDate, r.Session, r.ReadKg, r.CorrectedKg, r.EffectiveKg, r.Revision, r.Source, r.IsOffRoute,
            includeCollector && (onlyCollectorUserId is null || onlyCollectorUserId == r.CollectorUserId) ? names.GetValueOrDefault(r.CollectorUserId) : null, r.MeasuredAt, r.CreatedAt, r.LastCorrectedAt)).ToList();
    }

    public static bool SeesAllHouseholds(ICurrentUser user) => user.HasPermission(Perm.Milk.View);

    public static ApiException RecordNotFound() => new(ApiErrorCodes.NotFound, "Süt kaydı bulunamadı.", StatusCodes.Status404NotFound);

    /// <summary>Çiftçi yalnızca kendi hanesinin kaydını görür; başkasınınki "yok" gibi (404).</summary>
    public static void EnsureCanView(ICurrentUser user, Guid householdId)
    {
        var scope = user.ScopeFor(Perm.Milk.View, Perm.Milk.ViewOwn);
        if (scope == AccessScope.None || (scope == AccessScope.Own && user.HouseholdId != householdId)) throw RecordNotFound();
    }

    /// <summary>Tutar/fiyat yalnızca cari hesabı görebilene (mali izin): tümü ya da kendi hanesi.</summary>
    public static bool CanSeeAmounts(ICurrentUser user, Guid householdId)
    {
        var scope = user.ScopeFor(Perm.Ledger.View, Perm.Ledger.ViewOwn);
        return scope == AccessScope.All || (scope == AccessScope.Own && user.HouseholdId == householdId);
    }
}

/// <summary>Kaydın cari hesap durumu: geçerli revizyonun süt alacağı satırı var mı, dönemi kilitli mi (tutar/fiyat yalnızca ayrıntı ucunda kullanılır).</summary>
internal readonly record struct MilkRecordLedgerState(bool HasEarningEntry, bool PeriodClosed, decimal? UnitPrice, decimal? Amount);

/// <summary>
/// "Bu kaydı şimdi düzeltebilir miyim?" kuralının TEK yeri: kayıt ayrıntısı ve toplayıcı paketi aynı sonucu verir.
/// Kural: geçerli revizyonun cari satırı var + dönemi açık + <see cref="MilkCorrectionRules.Evaluate"/> izin verir.
/// </summary>
internal static class MilkCorrectability
{
    /// <summary>Verilen kayıtların cari durumunu TEK sorguda yükler (N+1 yok). Kayıt başına geçerli revizyonun süt alacağı satırına bakar.</summary>
    public static async Task<Dictionary<Guid, MilkRecordLedgerState>> LoadStates(AppDbContext db, IReadOnlyList<MilkRecord> records, CancellationToken ct)
    {
        var result = new Dictionary<Guid, MilkRecordLedgerState>();
        if (records.Count == 0) return result;
        var ids = records.Select(r => r.Id).ToList();
        var rows = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.SourceModule == LedgerSources.Milk && e.Category == LedgerCategory.MilkEarning && ids.Contains(e.SourceRecordId))
            .Select(e => new
            {
                e.SourceRecordId, e.SourceRevision, e.UnitPrice, e.Amount,
                Closed = db.SettlementPeriods.Any(p => p.Id == e.PeriodId && p.Status == PeriodStatus.Closed),
            }).ToListAsync(ct);
        var revisions = records.ToDictionary(r => r.Id, r => r.Revision);
        foreach (var x in rows.Where(x => revisions[x.SourceRecordId] == x.SourceRevision))
            result[x.SourceRecordId] = new MilkRecordLedgerState(true, x.Closed, x.UnitPrice, x.Amount);
        return result;
    }

    public static bool CanCorrect(ICurrentUser user, MilkRecord record, MilkRecordLedgerState state, DateTimeOffset now, int maxBackdateDays) =>
        state.HasEarningEntry && !state.PeriodClosed && user.UserId is { } me &&
        MilkCorrectionRules.Evaluate(user.HasPermission(Perm.Milk.CorrectAny), user.HasPermission(Perm.Milk.CorrectOwn), me, record.CollectorUserId,
            record.CollectionDate, record.CreatedAt, now, maxBackdateDays) == CorrectionDecision.Allowed;
}

// ---- Kayıt (tekli) ----
/// <summary>
/// Süt kaydı girer (toplayıcı). Hane + gün + sağım başına tek kayıt; istemci UUID'si idempotent: aynı UUID + aynı veri = mevcut kayıt (200, <c>alreadyExisted</c>),
/// aynı UUID + farklı veri = 409 <c>client_id_conflict</c>, aynı hane/gün/sağım için farklı UUID = 409 <c>milk_record_exists</c> (+ <c>existingRecord</c>).
/// </summary>
[RequirePermission(Perm.Milk.Create, Perm.Milk.CorrectAny)]
public sealed record RecordMilkCommand(
    Guid ClientId, Guid HouseholdId, DateOnly CollectionDate, MilkSession Session, decimal Kg,
    DateTimeOffset? MeasuredAt, MilkSource Source, string? DeviceReadingId) : ICommand<RecordMilkResultDto>, IOnBehalfOfHousehold
{
    public Guid? OnBehalfOfHouseholdId => HouseholdId;
}

internal sealed class RecordMilkValidator : AbstractValidator<RecordMilkCommand>
{
    public RecordMilkValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty().WithMessage("İstemci kimliği (UUID) gerekli.");
        RuleFor(x => x.HouseholdId).NotEmpty();
        RuleFor(x => x.Session).IsInEnum();
        RuleFor(x => x.Source).IsInEnum();
        RuleFor(x => x.Kg).GreaterThan(0);
    }
}

internal sealed class RecordMilkHandler(IMilkRecorder recorder, IMilkNotifier notifier, AppDbContext db, ICurrentUser user)
    : ICommandHandler<RecordMilkCommand, RecordMilkResultDto>
{
    public async Task<RecordMilkResultDto> Handle(RecordMilkCommand c, CancellationToken ct)
    {
        var input = new MilkRecordInput(c.ClientId, c.HouseholdId, c.CollectionDate, c.Session, c.Kg, c.MeasuredAt, c.Source, c.DeviceReadingId);
        var (record, existed) = await recorder.Record(input, user.UserId!.Value, ct);
        if (!existed)
        {
            await notifier.NotifyRecorded([record], ct);
            await db.SaveChangesAsync(ct);
        }
        return new RecordMilkResultDto((await MilkMapper.ToDtos(db, [record], true, ct, user.UserId))[0], existed);
    }
}

// ---- Toplu kayıt (offline eşitleme) ----
public sealed record RecordMilkItem(
    Guid ClientId, Guid HouseholdId, DateOnly CollectionDate, MilkSession Session, decimal Kg,
    DateTimeOffset? MeasuredAt, MilkSource Source, string? DeviceReadingId);

/// <summary>
/// Offline eşitleme: birden çok kayıt tek istekte; HER kayıt ayrı sonuçlanır (Created / AlreadyExisted / Conflict / Error), kısmi başarı mümkündür
/// (kötü bir kayıt diğerlerini düşürmez). İstek gövdesi geçerliyse HTTP 200 döner; sonuçlar sırayla <c>results</c>'tadır.
/// Bildirim: aynı haneye birden çok yeni kayıt TEK bildirimde birleştirilir.
/// </summary>
[RequirePermission(Perm.Milk.Create, Perm.Milk.CorrectAny)]
public sealed record RecordMilkBatchCommand(IReadOnlyList<RecordMilkItem> Items) : ICommand<MilkBatchResultDto>;

internal sealed class RecordMilkBatchValidator : AbstractValidator<RecordMilkBatchCommand>
{
    public RecordMilkBatchValidator(IOptions<MilkOptions> options)
    {
        RuleFor(x => x.Items).NotNull().Must(i => i is { Count: > 0 }).WithMessage("En az bir kayıt gerekli.")
            .Must(i => i is null || i.All(x => x is not null)).WithMessage("Kayıt listesinde boş öğe olamaz.")
            .Must(i => i is null || i.Count <= options.Value.MaxBatchSize).WithMessage($"Tek istekte en fazla {options.Value.MaxBatchSize} kayıt gönderilebilir.");
    }
}

internal sealed class RecordMilkBatchHandler(IMilkRecorder recorder, IMilkNotifier notifier, AppDbContext db, ICurrentUser user, IAuditContext audit)
    : ICommandHandler<RecordMilkBatchCommand, MilkBatchResultDto>
{
    public async Task<MilkBatchResultDto> Handle(RecordMilkBatchCommand c, CancellationToken ct)
    {
        var inputs = c.Items.Select(i => new MilkRecordInput(i.ClientId, i.HouseholdId, i.CollectionDate, i.Session, i.Kg, i.MeasuredAt, i.Source, i.DeviceReadingId)).ToList();
        var results = await recorder.RecordMany(inputs, user.UserId!.Value, ct);

        var created = results.Where(r => r.Outcome == MilkItemOutcome.Created).Select(r => r.Record!).ToList();
        await notifier.NotifyRecorded(created, ct);
        await db.SaveChangesAsync(ct);

        var dtos = (await MilkMapper.ToDtos(db, results.Where(r => r.Record is not null).Select(r => r.Record!).ToList(), true, ct, user.UserId)).ToDictionary(d => d.Id);
        var items = results.Select(r => new MilkBatchItemDto(r.ClientId, r.Outcome, r.Record is null ? null : dtos[r.Record.Id], r.ErrorCode, r.Message, r.Existing)).ToList();
        var result = new MilkBatchResultDto(items, items.Count(i => i.Outcome == MilkItemOutcome.Created), items.Count(i => i.Outcome == MilkItemOutcome.AlreadyExisted),
            items.Count(i => i.Outcome == MilkItemOutcome.Conflict), items.Count(i => i.Outcome == MilkItemOutcome.Error));
        // Audit "kim adına": tek haneli toplu istekte hane doldurulur; çok haneliyse özet metne hane sayısı yazılır (ana satırda tek hane olamaz).
        var householdIds = inputs.Select(i => i.HouseholdId).Where(h => h != Guid.Empty).Distinct().ToList();
        if (householdIds.Count == 1) audit.OnBehalfOfHouseholdId = householdIds[0];
        var households = householdIds.Count > 1 ? $" ({householdIds.Count} hane)" : "";
        audit.Details = new AuditDetails { Summary = $"Toplu süt kaydı{households}: {result.Created} yeni, {result.AlreadyExisted} zaten vardı, {result.Conflicts} çakışma, {result.Errors} hata" };
        return result;
    }
}

// ---- Düzeltme ----
/// <summary>
/// Süt kaydını düzeltir. Okunan değer değişmez; düzeltilmiş değer ayrı saklanır, her düzeltme ayrı satırdır (gerekçe zorunlu).
/// Toplayıcı yalnızca kendi kaydını ve yalnızca kaydı girdiği Türkiye günü içinde düzeltir; muhasebe dönem kilitlenene kadar. Kapalı dönemde düzeltme yok.
/// Cari hesapta önceki kaydın tersi + yeni değerle yeni kayıt yazılır.
/// </summary>
[RequirePermission(Perm.Milk.CorrectOwn, Perm.Milk.CorrectAny)]
public sealed record CorrectMilkRecordCommand(Guid RecordId, decimal NewKg, string Reason) : ICommand<MilkRecordDto>;

internal sealed class CorrectMilkRecordValidator : AbstractValidator<CorrectMilkRecordCommand>
{
    public CorrectMilkRecordValidator()
    {
        RuleFor(x => x.RecordId).NotEmpty();
        RuleFor(x => x.NewKg).GreaterThan(0);
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Düzeltme gerekçesi zorunludur.").MaximumLength(300);
    }
}

internal sealed class CorrectMilkRecordHandler(IMilkRecorder recorder, IMilkNotifier notifier, AppDbContext db, IAuditContext audit)
    : ICommandHandler<CorrectMilkRecordCommand, MilkRecordDto>
{
    public async Task<MilkRecordDto> Handle(CorrectMilkRecordCommand c, CancellationToken ct)
    {
        var household = await db.MilkRecords.AsNoTracking().Where(r => r.Id == c.RecordId).Select(r => (Guid?)r.HouseholdId).FirstOrDefaultAsync(ct)
            ?? throw MilkMapper.RecordNotFound();
        audit.OnBehalfOfHouseholdId = household; // "kim adına": kaydın hanesi (reddedilen denemede de görünür)
        audit.Note = c.Reason.Trim();
        var result = await recorder.Correct(c.RecordId, c.NewKg, c.Reason, ct);
        await notifier.NotifyCorrected(result.Record, result.OldKg, result.NewKg, ct);
        await db.SaveChangesAsync(ct);
        return (await MilkMapper.ToDtos(db, [result.Record], true, ct))[0];
    }
}

// ---- Kayıt ayrıntısı ve düzeltme geçmişi ----
/// <param name="Reason">Düzeltme gerekçesi yalnızca personele (tüm süt kayıtlarını görenlere) döner; çiftçi kendi kaydında null görür (Faz 2 ters kayıt kuralıyla aynı).</param>
public sealed record MilkCorrectionDto(int Revision, decimal OldKg, decimal NewKg, string? Reason, string CorrectedByName, DateTimeOffset CorrectedAt);

/// <param name="UnitPrice">Cari hesapta işlem anındaki birim fiyat (snapshot); yalnızca cari hesabı görebilene (mali izin), aksi halde null.</param>
/// <param name="Amount">Geçerli değerin tutarı; yalnızca cari hesabı görebilene.</param>
/// <param name="CanCorrect">Çağıran bu kaydı şimdi düzeltebilir mi (yetki kuralı + dönem açık).</param>
/// <param name="IsPeriodClosed">Kaydın dönemi kilitli mi (düzeltme yok).</param>
public sealed record MilkRecordDetailDto(
    MilkRecordDto Record, IReadOnlyList<MilkCorrectionDto> Corrections, decimal? UnitPrice, decimal? Amount, bool CanCorrect, bool IsPeriodClosed);

/// <summary>Kayıt ayrıntısı + düzeltme geçmişi. Çiftçi yalnızca kendi hanesinin kaydını görür (başkası 404).</summary>
[RequirePermission(Perm.Milk.View, Perm.Milk.ViewOwn)]
public sealed record GetMilkRecordQuery(Guid Id) : IQuery<MilkRecordDetailDto>;

internal sealed class GetMilkRecordHandler(AppDbContext db, ICurrentUser user, TimeProvider time, IOptions<MilkOptions> options) : IQueryHandler<GetMilkRecordQuery, MilkRecordDetailDto>
{
    public async Task<MilkRecordDetailDto> Handle(GetMilkRecordQuery q, CancellationToken ct)
    {
        var record = await db.MilkRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Id == q.Id, ct) ?? throw MilkMapper.RecordNotFound();
        MilkMapper.EnsureCanView(user, record.HouseholdId);
        var staff = MilkMapper.SeesAllHouseholds(user);

        var corrections = await db.MilkCorrections.AsNoTracking().Where(c => c.MilkRecordId == record.Id).OrderBy(c => c.Revision).ToListAsync(ct);
        var uIds = corrections.Select(c => c.CorrectedByUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);

        var state = (await MilkCorrectability.LoadStates(db, [record], ct)).GetValueOrDefault(record.Id);
        var periodClosed = state.PeriodClosed;
        var canCorrect = MilkCorrectability.CanCorrect(user, record, state, time.GetUtcNow(), options.Value.MaxBackdateDays);
        var money = MilkMapper.CanSeeAmounts(user, record.HouseholdId);

        return new MilkRecordDetailDto((await MilkMapper.ToDtos(db, [record], staff, ct))[0],
            corrections.Select(c => new MilkCorrectionDto(c.Revision, c.OldKg, c.NewKg, staff ? c.Reason : null, names.GetValueOrDefault(c.CorrectedByUserId) ?? "", c.CorrectedAt)).ToList(),
            money ? state.UnitPrice : null, money ? state.Amount : null, canCorrect, periodClosed);
    }
}

// ---- Günlük toplama listesi ----
public sealed record DailyMilkItemDto(MilkRecordDto Record, string? RouteName, int? RouteOrder);

/// <param name="TotalKg">Süzgece uyan TÜM kayıtların toplamı (yalnızca bu sayfa değil).</param>
public sealed record DailyMilkTotalsDto(int RecordCount, int HouseholdCount, decimal TotalKg, decimal MorningKg, decimal EveningKg, int OffRouteCount, int CorrectedCount);

public sealed record DailyMilkListDto(DateOnly Date, PagedResult<DailyMilkItemDto> Records, DailyMilkTotalsDto Totals);

/// <summary>Günlük toplama listesi: tarih (boşsa bugün, Türkiye), sağım, güzergah ve hane süzgeçli; toplamlarla. Tutar/fiyat içermez.</summary>
[RequirePermission(Perm.Milk.View)]
public sealed record ListDailyMilkQuery(DateOnly? Date, MilkSession? Session, Guid? RouteId, string? Search, bool? OffRouteOnly, int Page = 1, int PageSize = 50)
    : IQuery<DailyMilkListDto>;

internal sealed class ListDailyMilkHandler(AppDbContext db, TimeProvider time) : IQueryHandler<ListDailyMilkQuery, DailyMilkListDto>
{
    public async Task<DailyMilkListDto> Handle(ListDailyMilkQuery q, CancellationToken ct)
    {
        var date = q.Date ?? TurkeyTime.ToLocalDate(time.GetUtcNow());
        var query = db.MilkRecords.AsNoTracking().Where(r => r.CollectionDate == date);
        if (q.Session is { } s) query = query.Where(r => r.Session == s);
        if (q.RouteId is { } routeId)
            query = query.Where(r => db.MilkRouteHouseholds.Any(rh => rh.RouteId == routeId && rh.HouseholdId == r.HouseholdId));
        if (q.OffRouteOnly == true) query = query.Where(r => r.IsOffRoute);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = Paging.LikePattern(q.Search);
            query = query.Where(r => db.Households.Any(h => h.Id == r.HouseholdId && (EF.Functions.ILike(h.MemberNo, pattern) || EF.Functions.ILike(h.DisplayName, pattern))));
        }

        var agg = await query.GroupBy(_ => 1).Select(g => new
        {
            Count = g.Count(),
            Households = g.Select(r => r.HouseholdId).Distinct().Count(),
            Total = g.Sum(r => r.CorrectedKg ?? r.ReadKg),
            Morning = g.Where(r => r.Session == MilkSession.Morning).Sum(r => r.CorrectedKg ?? r.ReadKg),
            Evening = g.Where(r => r.Session == MilkSession.Evening).Sum(r => r.CorrectedKg ?? r.ReadKg),
            Off = g.Count(r => r.IsOffRoute),
            Corrected = g.Count(r => r.Revision > 0),
        }).FirstOrDefaultAsync(ct);
        var totals = agg is null ? new DailyMilkTotalsDto(0, 0, 0, 0, 0, 0, 0) : new DailyMilkTotalsDto(agg.Count, agg.Households, agg.Total, agg.Morning, agg.Evening, agg.Off, agg.Corrected);

        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var rows = await query.OrderBy(r => r.Session).ThenBy(r => r.CreatedAt).ThenBy(r => r.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var dtos = await MilkMapper.ToDtos(db, rows, true, ct);

        var hIds = rows.Select(r => r.HouseholdId).Distinct().ToList();
        var routes = await db.MilkRouteHouseholds.AsNoTracking().Where(rh => hIds.Contains(rh.HouseholdId))
            .Join(db.MilkRoutes, rh => rh.RouteId, r => r.Id, (rh, r) => new { rh.HouseholdId, r.Name, rh.SortOrder }).ToDictionaryAsync(x => x.HouseholdId, ct);
        var items = dtos.Select(d => new DailyMilkItemDto(d, routes.GetValueOrDefault(d.HouseholdId)?.Name, routes.GetValueOrDefault(d.HouseholdId)?.SortOrder)).ToList();
        return new DailyMilkListDto(date, new PagedResult<DailyMilkItemDto>(items, page, size, totals.RecordCount), totals);
    }
}

// ---- Hane bazında süt raporu ----
/// <param name="Amount">Gün tutarı (cari hesaptaki geçerli kayıtlar); yalnızca cari hesabı görebilene, aksi halde null.</param>
public sealed record MilkDayDto(
    DateOnly Date, decimal? MorningKg, decimal? EveningKg, decimal TotalKg, Guid? MorningRecordId, Guid? EveningRecordId,
    bool MorningCorrected, bool EveningCorrected, decimal? Amount);

/// <param name="IncludesAmounts">Tutarlar bu çağıran için dahil mi (mali izin yoksa false ve tutarlar null).</param>
public sealed record MilkHouseholdReportDto(
    LedgerHouseholdDto Household, DateOnly From, DateOnly To, IReadOnlyList<MilkDayDto> Days, int RecordCount, decimal TotalKg, decimal? TotalAmount, bool IncludesAmounts);

/// <summary>Hane bazında süt raporu: tarih aralığı (en çok 366 gün), günlük sabah/akşam, toplam kg ve (yetkiliyse) tutar. Çiftçi yalnızca kendi hanesini görür (başkası 404).</summary>
[RequirePermission(Perm.Milk.View, Perm.Milk.ViewOwn)]
public sealed record GetHouseholdMilkReportQuery(Guid HouseholdId, DateOnly? From, DateOnly? To) : IQuery<MilkHouseholdReportDto>;

internal sealed class GetHouseholdMilkReportHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : IQueryHandler<GetHouseholdMilkReportQuery, MilkHouseholdReportDto>
{
    public async Task<MilkHouseholdReportDto> Handle(GetHouseholdMilkReportQuery q, CancellationToken ct)
    {
        var scope = user.ScopeFor(Perm.Milk.View, Perm.Milk.ViewOwn);
        if (scope == AccessScope.None || (scope == AccessScope.Own && user.HouseholdId != q.HouseholdId)) throw LedgerAccess.HouseholdNotFound();
        var household = await LedgerAccess.LoadHousehold(db, q.HouseholdId, ct);

        var today = TurkeyTime.ToLocalDate(time.GetUtcNow());
        var to = q.To ?? today;
        var from = q.From ?? to.AddDays(-30);
        if (from > to) throw new ApiException(ApiErrorCodes.BadRequest, "Başlangıç tarihi bitişten sonra olamaz.");
        if (to.DayNumber - from.DayNumber > 365) throw new ApiException(ApiErrorCodes.BadRequest, "Tarih aralığı en fazla 366 gün olabilir.");

        var records = await db.MilkRecords.AsNoTracking().Where(r => r.HouseholdId == q.HouseholdId && r.CollectionDate >= from && r.CollectionDate <= to)
            .OrderBy(r => r.CollectionDate).ToListAsync(ct);

        var withAmounts = MilkMapper.CanSeeAmounts(user, q.HouseholdId);
        var amounts = new Dictionary<(Guid, int), decimal>();
        if (withAmounts && records.Count > 0)
        {
            var ids = records.Select(r => r.Id).ToList();
            amounts = (await db.LedgerEntries.AsNoTracking().Where(e => e.SourceModule == LedgerSources.Milk && e.Category == LedgerCategory.MilkEarning && ids.Contains(e.SourceRecordId))
                .Select(e => new { e.SourceRecordId, e.SourceRevision, e.Amount }).ToListAsync(ct)).ToDictionary(x => (x.SourceRecordId, x.SourceRevision), x => x.Amount);
        }

        decimal? AmountOf(MilkRecord? r) => r is null || !withAmounts ? null : amounts.GetValueOrDefault((r.Id, r.Revision));
        var days = records.GroupBy(r => r.CollectionDate).Select(g =>
        {
            var m = g.FirstOrDefault(r => r.Session == MilkSession.Morning);
            var e = g.FirstOrDefault(r => r.Session == MilkSession.Evening);
            decimal? amount = withAmounts ? (AmountOf(m) ?? 0) + (AmountOf(e) ?? 0) : null;
            return new MilkDayDto(g.Key, m?.EffectiveKg, e?.EffectiveKg, g.Sum(r => r.EffectiveKg), m?.Id, e?.Id, m?.Revision > 0, e?.Revision > 0, amount);
        }).ToList();
        return new MilkHouseholdReportDto(household, from, to, days, records.Count, records.Sum(r => r.EffectiveKg),
            withAmounts ? days.Sum(d => d.Amount ?? 0) : null, withAmounts);
    }
}

// ---- Cihaz okuması ----
public sealed record MilkDeviceReadingDto(decimal Kg, DateTimeOffset MeasuredAt, string ReadingId);

/// <summary>Ölçüm cihazının son okumasını getirir (sahte cihaz geliştirmede). Kayıt bu değerle <c>source = Device</c> ve <c>deviceReadingId</c> ile gönderilir.</summary>
[RequirePermission(Perm.Milk.Create)]
public sealed record ReadMilkDeviceQuery(Guid HouseholdId, MilkSession Session) : IQuery<MilkDeviceReadingDto>;

internal sealed class ReadMilkDeviceHandler(IMilkReadingSource source) : IQueryHandler<ReadMilkDeviceQuery, MilkDeviceReadingDto>
{
    public async Task<MilkDeviceReadingDto> Handle(ReadMilkDeviceQuery q, CancellationToken ct)
    {
        var r = await source.ReadLatest(q.HouseholdId, q.Session, ct);
        return new MilkDeviceReadingDto(r.Kg, r.MeasuredAt, r.ReadingId);
    }
}
