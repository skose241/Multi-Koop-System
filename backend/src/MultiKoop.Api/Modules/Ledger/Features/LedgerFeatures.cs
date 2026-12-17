using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Services;
using MultiKoop.Api.Modules.Settlement;

namespace MultiKoop.Api.Modules.Ledger.Features;

public sealed record PeriodDto(Guid Id, DateOnly StartDate, DateOnly EndDate, PeriodStatus Status, DateTimeOffset? ClosedAt);
public sealed record LedgerHouseholdDto(Guid Id, string MemberNo, string DisplayName);

/// <summary>Bakiye kalemleri (bkz. <see cref="HouseholdSettlement"/>). ClosingBalance &gt; 0: kooperatif haneye borçlu; &lt; 0: hane kooperatife borçlu.</summary>
public sealed record BalanceSummaryDto(decimal CarryIn, decimal MilkEarnings, decimal Deductions, decimal Payouts, decimal ClosingBalance)
{
    public static BalanceSummaryDto From(HouseholdSettlement s) => new(s.CarryIn, s.MilkEarnings, s.Deductions, s.Payouts, s.ClosingBalance);
    public static BalanceSummaryDto Empty { get; } = new(0, 0, 0, 0, 0);
}

/// <param name="SignedAmount">Alacak +, borç -.</param>
/// <param name="IsReversed">Bu kayıt için bir ters kayıt yazılmış.</param>
/// <param name="CanReverse">Çağıran bu kaydı genel ters kayıt yoluyla geri alabilir mi: ters kayıt izni var; kayıt ters kayıt değil, henüz ters çevrilmemiş, dönem devri değil, avans ödemesi değil (avans: "ödemeyi geri al") ve süt kaydından doğmamış (süt düzeltmesi). Ters kayıt satırlarının <c>sourceModule</c> değeri "Ledger"dır.</param>
/// <param name="ReversesEntryId">Bu bir ters kayıtsa, düzelttiği kaydın kimliği.</param>
/// <param name="ReversesEntryOccurredAt">Bu bir ters kayıtsa, düzelttiği kaydın işlem zamanı (başvuru için).</param>
/// <param name="Description">Kendi kapsamındaki (çiftçi) dökümde ters kayıtlar için genel "Düzeltme kaydı"; muhasebe gerekçesi yalnızca mali izinli personele döner.</param>
/// <param name="ActorUserId">Yalnızca mali izinli personele döner; çiftçi kapsamında null (işlemi yapanın adı <c>ActorName</c> ile görünür).</param>
public sealed record LedgerEntryDto(
    Guid Id, DateTimeOffset OccurredAt, LedgerCategory Category, string CategoryLabel, LedgerDirection Direction, decimal Amount, decimal SignedAmount,
    LedgerUnit? Unit, decimal? Quantity, decimal? UnitPrice, LedgerPaymentMethod? PaymentMethod, string SourceModule, string? Description,
    Guid? ActorUserId, string? ActorName, Guid? ReversesEntryId, DateTimeOffset? ReversesEntryOccurredAt, bool IsReversed, DateTimeOffset CreatedAt, bool CanReverse);

public sealed record StatementDto(LedgerHouseholdDto Household, PeriodDto? Period, BalanceSummaryDto Summary, PagedResult<LedgerEntryDto> Entries);

public sealed record PreviousPeriodBalanceDto(PeriodDto Period, BalanceSummaryDto Summary);

/// <summary>Bakiye özeti: açık (güncel) dönemin kalemleri + önceki dönemlerin kapanışları.</summary>
public sealed record BalanceOverviewDto(LedgerHouseholdDto Household, PeriodDto? CurrentPeriod, BalanceSummaryDto Current, IReadOnlyList<PreviousPeriodBalanceDto> Previous);

public sealed record HouseholdBalanceRowDto(LedgerHouseholdDto Household, BalanceSummaryDto Summary);
public sealed record LedgerEntryIdResult(Guid Id);

internal static class LedgerAccess
{
    public static ApiException HouseholdNotFound() => new(ApiErrorCodes.NotFound, "Hane bulunamadı.", StatusCodes.Status404NotFound);

    /// <summary>Çiftçi yalnızca kendi hanesini görür; başka haneyi "yok" gibi (404) görür. Mali izinli personel tüm haneleri görür.</summary>
    public static void EnsureCanView(ICurrentUser user, Guid householdId)
    {
        var scope = user.ScopeFor(Perm.Ledger.View, Perm.Ledger.ViewOwn);
        if (scope == AccessScope.None || (scope == AccessScope.Own && user.HouseholdId != householdId)) throw HouseholdNotFound();
    }

    public static PeriodDto ToDto(SettlementPeriod p) => new(p.Id, p.StartDate, p.EndDate, p.Status, p.ClosedAt);

    public static async Task<LedgerHouseholdDto> LoadHousehold(AppDbContext db, Guid id, CancellationToken ct) =>
        await db.Households.AsNoTracking().Where(h => h.Id == id).Select(h => new LedgerHouseholdDto(h.Id, h.MemberNo, h.DisplayName)).FirstOrDefaultAsync(ct)
        ?? throw HouseholdNotFound();

    /// <summary>Verilen dönem; boşsa şimdiki dönem (yoksa en son dönem; hiç dönem yoksa null).</summary>
    public static async Task<SettlementPeriod?> ResolvePeriod(AppDbContext db, IPeriodService periods, TimeProvider time, Guid? periodId, CancellationToken ct)
    {
        if (periodId is { } id)
            return await db.SettlementPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct)
                ?? throw new ApiException(ApiErrorCodes.NotFound, "Dönem bulunamadı.", StatusCodes.Status404NotFound);
        var today = TurkeyTime.ToLocalDate(time.GetUtcNow());
        return await periods.FindForDate(today, ct)
            ?? await db.SettlementPeriods.AsNoTracking().OrderByDescending(p => p.EndDate).FirstOrDefaultAsync(ct);
    }
}

// ---- Hane cari hesap dökümü ----
/// <summary>
/// Dönem boşsa şimdiki dönem. Kayıtlar eskiden yeniye sıralıdır (<c>NewestFirst</c> ile yeniden eskiye). Çiftçi yalnızca kendi hanesini görür (başkası 404).
/// <c>Source</c> verilirse yalnızca o kaynak modülün kayıtları (ve onların ters kayıtları) listelenir (örn. "Shop" = veresiye alışveriş; "Advance" = avans ödemesi); dönem özeti süzülmez.
/// </summary>
[RequirePermission(Perm.Ledger.View, Perm.Ledger.ViewOwn)]
public sealed record GetHouseholdStatementQuery(Guid HouseholdId, Guid? PeriodId, int Page = 1, int PageSize = 50, bool NewestFirst = false, string? Source = null) : IQuery<StatementDto>;

internal sealed class GetHouseholdStatementHandler(AppDbContext db, ICurrentUser user, IPeriodService periods, TimeProvider time)
    : IQueryHandler<GetHouseholdStatementQuery, StatementDto>
{
    public async Task<StatementDto> Handle(GetHouseholdStatementQuery q, CancellationToken ct)
    {
        LedgerAccess.EnsureCanView(user, q.HouseholdId);
        var household = await LedgerAccess.LoadHousehold(db, q.HouseholdId, ct);
        var period = await LedgerAccess.ResolvePeriod(db, periods, time, q.PeriodId, ct);
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        if (period is null)
            return new StatementDto(household, null, BalanceSummaryDto.Empty, new PagedResult<LedgerEntryDto>([], page, size, 0));

        var summary = SettlementCalculator.CalculateOne(q.HouseholdId, await LedgerAggregates.ForPeriod(db, period.Id, q.HouseholdId, ct));
        var query = db.LedgerEntries.AsNoTracking().Where(e => e.HouseholdId == q.HouseholdId && e.PeriodId == period.Id);
        if (!string.IsNullOrWhiteSpace(q.Source))
        {
            var source = q.Source.Trim();
            if (!LedgerSources.All.Contains(source)) throw new ApiException(ApiErrorCodes.BadRequest, "Geçersiz kaynak modül.");
            query = query.Where(e => e.SourceModule == source || (e.ReversesEntryId != null && db.LedgerEntries.Any(o => o.Id == e.ReversesEntryId && o.SourceModule == source)));
        }
        var total = await query.CountAsync(ct);
        var ordered = q.NewestFirst
            ? query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
            : query.OrderBy(e => e.OccurredAt).ThenBy(e => e.CreatedAt).ThenBy(e => e.Id);
        var rows = await ordered
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);

        var actorIds = rows.Where(r => r.ActorUserId != null).Select(r => r.ActorUserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => actorIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName })
            .ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var ids = rows.Select(r => r.Id).ToList();
        var reversed = (await db.LedgerEntries.AsNoTracking().Where(e => e.ReversesEntryId != null && ids.Contains(e.ReversesEntryId.Value))
            .Select(e => e.ReversesEntryId!.Value).ToListAsync(ct)).ToHashSet();

        var reversesIds = rows.Where(r => r.ReversesEntryId != null).Select(r => r.ReversesEntryId!.Value).Distinct().ToList();
        var originals = await db.LedgerEntries.AsNoTracking().Where(e => reversesIds.Contains(e.Id)).Select(e => new { e.Id, e.OccurredAt, e.SourceModule })
            .ToDictionaryAsync(x => x.Id, ct);

        // Kapsam: yalnızca mali izinli personel (Ledger.View) muhasebe gerekçesini ve işlemi yapanın kimliğini (GUID) görür;
        // çiftçi kendi dökümünde ters kayıtlar için genel metin ve düzelttiği kaydın başvurusunu görür (işlemi yapanın adı yine görünür).
        var full = user.ScopeFor(Perm.Ledger.View, Perm.Ledger.ViewOwn) == AccessScope.All;
        var mayReverse = user.HasPermission(Perm.Ledger.EntryReverse);
        var milkIds = rows.Where(r => r.SourceModule == LedgerSources.Milk).Select(r => r.SourceRecordId).Distinct().ToList();
        var milkBound = milkIds.Count == 0 ? new HashSet<Guid>() : (await db.MilkRecords.AsNoTracking().Where(m => milkIds.Contains(m.Id)).Select(m => m.Id).ToListAsync(ct)).ToHashSet();
        var items = rows.Select(e => new LedgerEntryDto(e.Id, e.OccurredAt, e.Category, LedgerLabels.EntryLabel(e.Category, e.ReversesEntryId is { } orig && originals.TryGetValue(orig, out var o) ? o.SourceModule : e.SourceModule), e.Direction, e.Amount, e.SignedAmount,
            e.Unit, e.Quantity, e.UnitPrice, e.PaymentMethod, e.SourceModule,
            full || e.ReversesEntryId is null ? e.Description : "Düzeltme kaydı",
            full ? e.ActorUserId : null, e.ActorUserId is { } a ? names.GetValueOrDefault(a) : null,
            e.ReversesEntryId, e.ReversesEntryId is { } rid && originals.TryGetValue(rid, out var od) ? od.OccurredAt : null, reversed.Contains(e.Id), e.CreatedAt,
            mayReverse && LedgerReversibility.CanReverseGenerally(e.Category, e.SourceModule, e.ReversesEntryId is not null, reversed.Contains(e.Id),
                milkBound.Contains(e.SourceRecordId)))).ToList();
        return new StatementDto(household, LedgerAccess.ToDto(period), BalanceSummaryDto.From(summary), new PagedResult<LedgerEntryDto>(items, page, size, total));
    }
}

// ---- Bakiye özeti ----
/// <summary>
/// Hanenin güncel bakiyesi = şimdiki dönemdeki kayıtların net toplamı (önceki dönemden devir bu dönemin içinde bir kayıttır;
/// bu yüzden tüm dönemler toplanmaz). Önceki dönemlerin kapanış kalemleri de döner (son 12).
/// </summary>
[RequirePermission(Perm.Ledger.View, Perm.Ledger.ViewOwn)]
public sealed record GetHouseholdBalanceQuery(Guid HouseholdId) : IQuery<BalanceOverviewDto>;

internal sealed class GetHouseholdBalanceHandler(AppDbContext db, ICurrentUser user, IPeriodService periods, TimeProvider time)
    : IQueryHandler<GetHouseholdBalanceQuery, BalanceOverviewDto>
{
    public async Task<BalanceOverviewDto> Handle(GetHouseholdBalanceQuery q, CancellationToken ct)
    {
        LedgerAccess.EnsureCanView(user, q.HouseholdId);
        var household = await LedgerAccess.LoadHousehold(db, q.HouseholdId, ct);
        var today = TurkeyTime.ToLocalDate(time.GetUtcNow());
        var current = await periods.FindForDate(today, ct);

        var recent = await db.SettlementPeriods.AsNoTracking().OrderByDescending(p => p.EndDate).Take(13).ToListAsync(ct);
        var recentIds = recent.Select(p => p.Id).ToList();
        var rows = await db.LedgerEntries.AsNoTracking().Where(e => e.HouseholdId == q.HouseholdId && recentIds.Contains(e.PeriodId))
            .GroupBy(e => new { e.PeriodId, e.Category, e.Direction })
            .Select(g => new { g.Key.PeriodId, g.Key.Category, g.Key.Direction, Total = g.Sum(e => e.Amount) }).ToListAsync(ct);

        BalanceSummaryDto For(Guid periodId) => BalanceSummaryDto.From(SettlementCalculator.CalculateOne(q.HouseholdId,
            rows.Where(r => r.PeriodId == periodId).Select(r => new CalcEntry(q.HouseholdId, r.Category, r.Direction, r.Total))));

        var previous = recent.Where(p => p.Id != current?.Id).Take(12).Select(p => new PreviousPeriodBalanceDto(LedgerAccess.ToDto(p), For(p.Id))).ToList();
        return new BalanceOverviewDto(household, current is null ? null : LedgerAccess.ToDto(current),
            current is null ? BalanceSummaryDto.Empty : For(current.Id), previous);
    }
}

// ---- Tüm hanelerin bakiyeleri (mali izinli personel) ----
[RequirePermission(Perm.Ledger.View)]
public sealed record ListHouseholdBalancesQuery(Guid? PeriodId, string? Search, int Page = 1, int PageSize = 20) : IQuery<PagedResult<HouseholdBalanceRowDto>>;

internal sealed class ListHouseholdBalancesHandler(AppDbContext db, IPeriodService periods, TimeProvider time)
    : IQueryHandler<ListHouseholdBalancesQuery, PagedResult<HouseholdBalanceRowDto>>
{
    public async Task<PagedResult<HouseholdBalanceRowDto>> Handle(ListHouseholdBalancesQuery q, CancellationToken ct)
    {
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var period = await LedgerAccess.ResolvePeriod(db, periods, time, q.PeriodId, ct);
        if (period is null) return new PagedResult<HouseholdBalanceRowDto>([], page, size, 0);

        var calc = SettlementCalculator.Calculate(await LedgerAggregates.ForPeriod(db, period.Id, null, ct));
        var ids = calc.Select(c => c.HouseholdId).ToList();
        var households = db.Households.AsNoTracking().Where(h => ids.Contains(h.Id));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = Paging.LikePattern(q.Search);
            households = households.Where(h => EF.Functions.ILike(h.MemberNo, pattern) || EF.Functions.ILike(h.DisplayName, pattern));
        }
        var matched = await households.OrderBy(h => h.MemberNo).Select(h => new LedgerHouseholdDto(h.Id, h.MemberNo, h.DisplayName)).ToListAsync(ct);
        var byId = calc.ToDictionary(c => c.HouseholdId);
        var items = matched.Skip((page - 1) * size).Take(size).Select(h => new HouseholdBalanceRowDto(h, BalanceSummaryDto.From(byId[h.Id]))).ToList();
        return new PagedResult<HouseholdBalanceRowDto>(items, page, size, matched.Count);
    }
}

// ---- Ters kayıt (mali düzeltme) ----
/// <summary>Kaydı silmez/değiştirmez; yönü tersine ters kayıt ekler (şimdiki açık döneme). Aynı kayıt iki kez ters çevrilemez.</summary>
[RequirePermission(Perm.Ledger.EntryReverse)]
public sealed record ReverseLedgerEntryCommand(Guid EntryId, string Reason) : ICommand<LedgerEntryIdResult>;

internal sealed class ReverseLedgerEntryValidator : AbstractValidator<ReverseLedgerEntryCommand>
{
    public ReverseLedgerEntryValidator()
    {
        RuleFor(x => x.EntryId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(3).MaximumLength(300).WithName("Gerekçe");
    }
}

internal sealed class ReverseLedgerEntryHandler(AppDbContext db, ILedger ledger, IPeriodService periods, IAuditContext audit, ICurrentUser user, TimeProvider time)
    : ICommandHandler<ReverseLedgerEntryCommand, LedgerEntryIdResult>
{
    public async Task<LedgerEntryIdResult> Handle(ReverseLedgerEntryCommand c, CancellationToken ct)
    {
        var found = await db.LedgerEntries.AsNoTracking().Where(e => e.Id == c.EntryId).Select(e => new { e.HouseholdId, e.SourceModule, e.SourceRecordId }).FirstOrDefaultAsync(ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Cari hesap kaydı bulunamadı.", StatusCodes.Status404NotFound);
        var household = (Guid?)found.HouseholdId;
        // Süt kaydından doğan cari kayıt yalnızca süt düzeltmesiyle düzeltilir (aksi halde süt kaydı ile defter ayrışır).
        if (found.SourceModule == LedgerSources.Milk && await db.MilkRecords.AnyAsync(r => r.Id == found.SourceRecordId, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu cari kayıt bir süt kaydından doğdu; düzeltmek için süt kaydı düzeltmesini kullanın.", StatusCodes.Status409Conflict);
        audit.OnBehalfOfHouseholdId = household; // "kim adına": düzeltilen kaydın hanesi (başarısız denemede de görünür)
        audit.Note = c.Reason.Trim();
        // Avans ödemesinin defter kaydı avans/kasa ile birlikte tutarlı kalmalı: yalnızca "avans ödemesini geri al" işlemiyle düzeltilir.
        if (found.SourceModule == LedgerSources.Advance)
            throw new ApiException(ApiErrorCodes.Conflict, "Bu cari kayıt bir avans ödemesinden doğdu; düzeltmek için \"avans ödemesini geri al\" işlemini kullanın.", StatusCodes.Status409Conflict);
        // Su/makine kullanımı rezervasyonla birlikte tutarlı kalmalı: yalnızca rezervasyon kullanım düzeltmesi / "kullanılmadı" geri almasıyla düzeltilir.
        if (found.SourceModule is LedgerSources.Water or LedgerSources.Machine)
            throw new ApiException(ApiErrorCodes.Conflict, "Bu cari kayıt bir su/makine rezervasyonundan doğdu; düzeltmek için rezervasyonun kullanım düzeltmesini (ya da kullanılmadı geri almasını) kullanın.", StatusCodes.Status409Conflict);
        // Veresiye satışın ters kaydı satış kaydını da iptal işaretler (satış listesi ile defter ayrışmasın). Satışın kilidi, defter kilitlerinden ÖNCE alınır.
        // Kilit sırası (AdvisoryLocks): önce dönem hazırlama, sonra kaynak kilitleri.
        await periods.EnsureForDate(TurkeyTime.ToLocalDate(time.GetUtcNow()), ct);
        var sale = found.SourceModule == LedgerSources.Shop ? await db.CreditSales.AsNoTracking().Where(s => s.Id == found.SourceRecordId).Select(s => new { s.ClientId }).FirstOrDefaultAsync(ct) : null;
        if (sale is not null) await AdvisoryLocks.Acquire(db, AdvisoryLocks.ShopSale(sale.ClientId), ct);
        var result = sale is not null ? await LedgerReversal.ReverseFollowingPeriodRule(db, ledger, c.EntryId, c.Reason, ct) : await ledger.Reverse(c.EntryId, c.Reason, ct); // veresiye: iptalle aynı dönem kuralı
        if (sale is not null)
        {
            var row = await db.CreditSales.FirstAsync(s => s.Id == found.SourceRecordId, ct);
            row.CancelledAt = time.GetUtcNow();
            row.CancelledByUserId = user.UserId;
            row.CancelReason = c.Reason.Trim();
            row.ReversalEntryId = result.EntryId;
        }
        return new LedgerEntryIdResult(result.EntryId);
    }
}
