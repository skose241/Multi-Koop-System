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
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Services;
using MultiKoop.Api.Modules.Shop.Domain;

namespace MultiKoop.Api.Modules.Shop.Features;

/// <param name="CreatedByName">Satışı giren kasiyer.</param>
/// <param name="CancelledByName">İptal eden kullanıcı (kasiyer ya da muhasebe).</param>
public sealed record CreditSaleDto(
    Guid Id, Guid ClientId, Guid HouseholdId, string MemberNo, string HouseholdName, decimal Amount, string? ReceiptNo, string? Description, DateOnly SaleDate,
    Guid CreatedByUserId, string? CreatedByName, DateTimeOffset CreatedAt, bool IsCancelled, DateTimeOffset? CancelledAt, string? CancelledByName, string? CancelReason,
    Guid LedgerEntryId, bool CanCancel);

/// <param name="AlreadyExisted">Aynı istemci UUID'siyle aynı veri daha önce kaydedilmişti (tekrar yazılmadı).</param>
public sealed record CreditSaleResultDto(CreditSaleDto Sale, bool AlreadyExisted);

internal static class ShopMapper
{
    public static async Task<List<CreditSaleDto>> ToDtos(AppDbContext db, ICurrentUser user, IReadOnlyList<CreditSale> sales, DateTimeOffset now, CancellationToken ct)
    {
        var hIds = sales.Select(s => s.HouseholdId).Distinct().ToList();
        var households = await db.Households.AsNoTracking().Where(h => hIds.Contains(h.Id)).Select(h => new { h.Id, h.MemberNo, h.DisplayName }).ToDictionaryAsync(h => h.Id, ct);
        var uIds = sales.Select(s => s.CreatedByUserId).Concat(sales.Where(s => s.CancelledByUserId != null).Select(s => s.CancelledByUserId!.Value)).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var canReverseAny = user.HasPermission(Perm.Ledger.EntryReverse);
        return sales.Select(s => new CreditSaleDto(s.Id, s.ClientId, s.HouseholdId, households.GetValueOrDefault(s.HouseholdId)?.MemberNo ?? "",
            households.GetValueOrDefault(s.HouseholdId)?.DisplayName ?? "", s.Amount, s.ReceiptNo, s.Description, s.SaleDate,
            s.CreatedByUserId, names.GetValueOrDefault(s.CreatedByUserId), s.CreatedAt, s.IsCancelled, s.CancelledAt,
            s.CancelledByUserId is { } c ? names.GetValueOrDefault(c) : null, s.CancelReason, s.LedgerEntryId,
            !s.IsCancelled && user.UserId is { } me && (user.HasPermission(Perm.Credit.SaleCreate) || canReverseAny)
                && ShopRules.EvaluateCancel(canReverseAny, me, s.CreatedByUserId, s.CreatedAt, now) == SaleCancelDecision.Allowed)).ToList();
    }
}

// ---- Veresiye satış girişi ----
/// <summary>
/// Veresiye satışı girer (kasiyer): hane + tutar + fiş no/açıklama; ürün/barkod yok. Cari hesaba "Shop" kaynağıyla borç (kesinti) yazılır.
/// İstemci UUID'si idempotent: aynı UUID + aynı veri = mevcut kayıt (alreadyExisted), aynı UUID + farklı veri = 409 <c>client_id_conflict</c>.
/// Aynı hanede aynı fiş no ile iptal edilmemiş satış varsa 409 <c>receipt_no_exists</c> (çift giriş engeli; iptal edilen fişin numarası yeniden kullanılabilir).
/// Tarih bugün ya da en çok 2 gün öncesi; kapalı döneme düşen tarih 409 <c>period_closed</c>. Pasif haneye girilemez.
/// </summary>
[RequirePermission(Perm.Credit.SaleCreate)]
public sealed record CreateCreditSaleCommand(Guid ClientId, Guid HouseholdId, decimal Amount, string? ReceiptNo, string? Description, DateOnly? SaleDate)
    : ICommand<CreditSaleResultDto>, IOnBehalfOfHousehold
{
    public Guid? OnBehalfOfHouseholdId => HouseholdId;
}

internal sealed class CreateCreditSaleValidator : AbstractValidator<CreateCreditSaleCommand>
{
    public CreateCreditSaleValidator(IOptions<ShopOptions> options)
    {
        RuleFor(x => x.ClientId).NotEmpty().WithMessage("İstemci kimliği (UUID) gerekli.");
        RuleFor(x => x.HouseholdId).NotEmpty().WithMessage("Hane gerekli.");
        RuleFor(x => x.Amount).Must(a => ShopRules.ValidateAmount(a, options.Value.MaxSaleAmount) is null)
            .WithMessage(x => ShopRules.ValidateAmount(x.Amount, options.Value.MaxSaleAmount) ?? "");
        RuleFor(x => x.ReceiptNo).MaximumLength(ShopRules.MaxReceiptLength).WithMessage("Fiş no en fazla 50 karakter olabilir.");
        RuleFor(x => x.Description).MaximumLength(300);
    }
}

internal sealed class CreateCreditSaleHandler(
    AppDbContext db, ILedger ledger, IPeriodService periods, ICurrentUser user, TimeProvider time, IOptions<ShopOptions> options)
    : ICommandHandler<CreateCreditSaleCommand, CreditSaleResultDto>
{
    public async Task<CreditSaleResultDto> Handle(CreateCreditSaleCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var now = time.GetUtcNow();
        var today = TurkeyTime.ToLocalDate(now);
        var saleDate = c.SaleDate ?? today;
        var receipt = ShopRules.NormalizeReceiptNo(c.ReceiptNo);
        var description = string.IsNullOrWhiteSpace(c.Description) ? null : c.Description.Trim();

        // Hızlı yol: aynı istemci UUID'si daha önce yazılmışsa idempotent yanıt (tarih/geriye dönük sınırdan etkilenmez).
        var byClient = await db.CreditSales.AsNoTracking().FirstOrDefaultAsync(s => s.ClientId == c.ClientId, ct);
        if (byClient is not null) return await Repeat(byClient, c, receipt, now, ct);

        if (saleDate > today) throw new ApiException(ApiErrorCodes.BadRequest, "Gelecek tarihli veresiye satış girilemez.");
        if (!ShopRules.IsBackdateAllowed(saleDate, today, options.Value.MaxBackdateDays))
            throw new ApiException(ApiErrorCodes.ShopBackdateLimit, ShopRules.BackdateMessage(options.Value.MaxBackdateDays), StatusCodes.Status403Forbidden);

        // Kilit sırası (AdvisoryLocks): dönem hazırlama -> satış kilidi -> defter.
        var occurredAt = ShopRules.OccurredAt(saleDate, now);
        var period = await periods.EnsureForDate(TurkeyTime.ToLocalDate(occurredAt), ct);
        if (period.Status != PeriodStatus.Open)
            throw new ApiException(ApiErrorCodes.PeriodClosed, "Bu tarihin dönemi kilitli; veresiye satış girilemez.", StatusCodes.Status409Conflict);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.ShopSale(c.ClientId), ct);

        byClient = await db.CreditSales.AsNoTracking().FirstOrDefaultAsync(s => s.ClientId == c.ClientId, ct);
        if (byClient is not null) return await Repeat(byClient, c, receipt, now, ct);

        var household = await db.Households.AsNoTracking().Where(h => h.Id == c.HouseholdId).Select(h => new { h.Status }).FirstOrDefaultAsync(ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Hane bulunamadı.", StatusCodes.Status404NotFound);
        if (household.Status != HouseholdStatus.Active)
            throw new ApiException(ApiErrorCodes.Conflict, "Hane pasif; veresiye satış girilemez.", StatusCodes.Status409Conflict);

        if (receipt is not null)
        {
            // Hane + fiş no: kilit altında kontrol (DB'deki kısmi tekil indeks son savunma). İptal edilmiş fişin numarası yeniden kullanılabilir.
            var dup = await db.CreditSales.AsNoTracking().Where(s => s.HouseholdId == c.HouseholdId && s.ReceiptNo == receipt && s.CancelledAt == null)
                .Select(s => new { s.Id, s.SaleDate, s.Amount }).FirstOrDefaultAsync(ct);
            if (dup is not null)
                throw new ApiException(ApiErrorCodes.ReceiptNoExists,
                    $"Bu hanede {receipt} numaralı fiş zaten girilmiş ({dup.SaleDate:dd.MM.yyyy}, {dup.Amount:N2} TL). Yanlış girdiyseniz önce o satışı iptal edin.",
                    StatusCodes.Status409Conflict) { Extensions = new Dictionary<string, object?> { ["existingSaleId"] = dup.Id } };
        }

        var sale = new CreditSale
        {
            Id = Guid.CreateVersion7(), ClientId = c.ClientId, HouseholdId = c.HouseholdId, Amount = c.Amount, ReceiptNo = receipt, Description = description,
            SaleDate = saleDate, CreatedByUserId = me, CreatedAt = now,
        };
        // Defter: kesinti (borç), kaynak = satış kaydı. Aynı SaveChanges'te yazılır; birim/miktar/fiyat yok (fiş toplamı).
        var entry = await ledger.Append(new LedgerAppendRequest(c.HouseholdId, LedgerDirection.Debit, LedgerCategory.ModuleCharge, c.Amount,
            LedgerSources.Shop, sale.Id, 0, null, null, null, ShopRules.LedgerDescription(receipt, description), occurredAt), ct);
        sale.LedgerEntryId = entry.EntryId;
        db.CreditSales.Add(sale);
        await Save(ct);
        return new CreditSaleResultDto((await ShopMapper.ToDtos(db, user, [sale], now, ct))[0], false);
    }

    /// <summary>Aynı UUID: aynı veri (hane, tutar, fiş no) ise idempotent tekrar; farklıysa 409.</summary>
    private async Task<CreditSaleResultDto> Repeat(CreditSale existing, CreateCreditSaleCommand c, string? receipt, DateTimeOffset now, CancellationToken ct)
    {
        if (existing.HouseholdId != c.HouseholdId || existing.Amount != c.Amount || existing.ReceiptNo != receipt)
            throw new ApiException(ApiErrorCodes.ClientIdReused, "Bu istemci kimliği farklı bir veresiye satış için kullanılmış; yeni bir kimlikle gönderin.", StatusCodes.Status409Conflict);
        return new CreditSaleResultDto((await ShopMapper.ToDtos(db, user, [existing], now, ct))[0], true);
    }

    private async Task Save(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
    }
}

// ---- İptal ----
/// <summary>
/// Veresiye satışı iptal eder (gerekçe zorunlu): cari hesapta ters kayıt yazılır, satış silinmez. Kasiyer yalnızca KENDİ girdiği satışı ve girdiği gün
/// (Türkiye günü) içinde iptal eder; ters kayıt yetkisi sahibi (muhasebe) sonrasında da iptal eder. Satışın dönemi açıksa ters kayıt aynı döneme,
/// kapanmışsa şimdiki döneme yazılır.
/// </summary>
[RequirePermission(Perm.Credit.SaleCreate, Perm.Ledger.EntryReverse)]
public sealed record CancelCreditSaleCommand(Guid SaleId, string Reason) : ICommand<CreditSaleDto>;

internal sealed class CancelCreditSaleValidator : AbstractValidator<CancelCreditSaleCommand>
{
    public CancelCreditSaleValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().WithMessage("İptal gerekçesi zorunludur.").MinimumLength(3).MaximumLength(300);
    }
}

internal sealed class CancelCreditSaleHandler(AppDbContext db, ILedger ledger, IPeriodService periods, ICurrentUser user, IAuditContext audit, TimeProvider time)
    : ICommandHandler<CancelCreditSaleCommand, CreditSaleDto>
{
    public async Task<CreditSaleDto> Handle(CancelCreditSaleCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.CreditSales.AsNoTracking().Where(s => s.Id == c.SaleId).Select(s => new { s.ClientId, s.HouseholdId }).FirstOrDefaultAsync(ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Veresiye satış bulunamadı.", StatusCodes.Status404NotFound);
        audit.OnBehalfOfHouseholdId = head.HouseholdId;
        audit.Note = c.Reason.Trim();

        var now = time.GetUtcNow();
        await periods.EnsureForDate(TurkeyTime.ToLocalDate(now), ct); // dönem oluşturma kilidi, satış kilidinden ÖNCE (sabit kilit sırası)
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.ShopSale(head.ClientId), ct);
        var sale = await db.CreditSales.FirstAsync(s => s.Id == c.SaleId, ct); // kilitten SONRA taze okuma
        if (sale.IsCancelled) throw new ApiException(ApiErrorCodes.Conflict, "Bu satış zaten iptal edilmiş.", StatusCodes.Status409Conflict);

        var decision = ShopRules.EvaluateCancel(user.HasPermission(Perm.Ledger.EntryReverse), me, sale.CreatedByUserId, sale.CreatedAt, now);
        if (decision != SaleCancelDecision.Allowed)
            throw new ApiException(ApiErrorCodes.Forbidden, ShopRules.CancelMessage(decision), StatusCodes.Status403Forbidden);

        var originalPeriodOpen = await db.LedgerEntries.AsNoTracking().Where(e => e.Id == sale.LedgerEntryId)
            .Join(db.SettlementPeriods, e => e.PeriodId, p => p.Id, (_, p) => p.Status).FirstAsync(ct) == PeriodStatus.Open;
        var reason = $"Veresiye satış iptali: {c.Reason.Trim()}";
        var reversal = originalPeriodOpen ? await ledger.ReverseInSamePeriod(sale.LedgerEntryId, reason, ct) : await ledger.Reverse(sale.LedgerEntryId, reason, ct);

        sale.CancelledAt = now;
        sale.CancelledByUserId = me;
        sale.CancelReason = c.Reason.Trim();
        sale.ReversalEntryId = reversal.EntryId;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return (await ShopMapper.ToDtos(db, user, [sale], now, ct))[0];
    }
}

// ---- Liste ve ayrıntı (personel) ----
public sealed record CreditSaleListDto(PagedResult<CreditSaleDto> Page, int ActiveCount, decimal ActiveTotal);

/// <summary>
/// Veresiye satış listesi (personel: kasiyer ve cari hesabı görenler). Tarih (alışveriş günü), hane, fiş no süzgeçleri; en yeni önce.
/// Toplamlar iptal edilmemiş satırlardan ve TÜM süzülmüş sonuçtan hesaplanır (yalnızca sayfadan değil).
/// </summary>
[RequirePermission(Perm.Credit.SaleCreate, Perm.Ledger.View)]
public sealed record ListCreditSalesQuery(DateOnly? From, DateOnly? To, Guid? HouseholdId, string? Search, bool IncludeCancelled = true, int Page = 1, int PageSize = 50)
    : IQuery<CreditSaleListDto>;

internal sealed class ListCreditSalesHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : IQueryHandler<ListCreditSalesQuery, CreditSaleListDto>
{
    public async Task<CreditSaleListDto> Handle(ListCreditSalesQuery q, CancellationToken ct)
    {
        var query = db.CreditSales.AsNoTracking().AsQueryable();
        if (q.From is { } from) query = query.Where(s => s.SaleDate >= from);
        if (q.To is { } to) query = query.Where(s => s.SaleDate <= to);
        if (q.HouseholdId is { } h) query = query.Where(s => s.HouseholdId == h);
        if (!q.IncludeCancelled) query = query.Where(s => s.CancelledAt == null);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = Paging.LikePattern(q.Search);
            query = query.Where(s => (s.ReceiptNo != null && EF.Functions.ILike(s.ReceiptNo, pattern)) || (s.Description != null && EF.Functions.ILike(s.Description, pattern))
                || db.Households.Any(x => x.Id == s.HouseholdId && (EF.Functions.ILike(x.MemberNo, pattern) || EF.Functions.ILike(x.DisplayName, pattern))));
        }
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var active = query.Where(s => s.CancelledAt == null);
        var activeCount = await active.CountAsync(ct);
        var activeTotal = await active.SumAsync(s => (decimal?)s.Amount, ct) ?? 0m;
        var rows = await query.OrderByDescending(s => s.SaleDate).ThenByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var items = await ShopMapper.ToDtos(db, user, rows, time.GetUtcNow(), ct);
        return new CreditSaleListDto(new PagedResult<CreditSaleDto>(items, page, size, total), activeCount, activeTotal);
    }
}

[RequirePermission(Perm.Credit.SaleCreate, Perm.Ledger.View)]
public sealed record GetCreditSaleQuery(Guid SaleId) : IQuery<CreditSaleDto>;

internal sealed class GetCreditSaleHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : IQueryHandler<GetCreditSaleQuery, CreditSaleDto>
{
    public async Task<CreditSaleDto> Handle(GetCreditSaleQuery q, CancellationToken ct)
    {
        var sale = await db.CreditSales.AsNoTracking().FirstOrDefaultAsync(s => s.Id == q.SaleId, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Veresiye satış bulunamadı.", StatusCodes.Status404NotFound);
        return (await ShopMapper.ToDtos(db, user, [sale], time.GetUtcNow(), ct))[0];
    }
}
