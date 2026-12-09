using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Veterinary.Domain;
using MultiKoop.Api.Modules.Veterinary.Services;

namespace MultiKoop.Api.Modules.Veterinary.Features;

// =====================================================================================================
// Müşteri bazında borç/ödeme özeti
// =====================================================================================================

/// <param name="Billed">İptal edilmemiş işlemlerin toplamı.</param>
/// <param name="Paid">İptal edilmemiş ödemelerin işlemlere dağıtılan toplamı.</param>
public sealed record VetBalanceDto(
    VetPartyDto Customer, int RecordCount, decimal Billed, decimal Paid, decimal Outstanding, DateTimeOffset? LastRecordAt, DateTimeOffset? LastPaymentAt);

public sealed record VetBalanceListDto(PagedResult<VetBalanceDto> Items, decimal TotalBilled, decimal TotalPaid, decimal TotalOutstanding);

internal static class VetBalanceLoader
{
    public static async Task<List<VetBalanceDto>> LoadAll(AppDbContext db, Guid me, bool revealPhone, CancellationToken ct)
    {
        var records = await db.VetRecords.AsNoTracking().Where(r => r.VetUserId == me && r.Status == VetRecordStatus.Active)
            .GroupBy(r => new { r.HouseholdId, r.CustomerId })
            .Select(g => new { g.Key.HouseholdId, g.Key.CustomerId, Count = g.Count(), Billed = g.Sum(r => r.Total), Last = g.Max(r => r.PerformedAt) }).ToListAsync(ct);
        var paid = await db.VetPaymentAllocations.AsNoTracking().Where(a => a.Payment.CancelledAt == null)
            .Join(db.VetRecords.Where(r => r.VetUserId == me && r.Status == VetRecordStatus.Active), a => a.RecordId, r => r.Id, (a, r) => new { r.HouseholdId, r.CustomerId, a.Amount })
            .GroupBy(x => new { x.HouseholdId, x.CustomerId }).Select(g => new { g.Key.HouseholdId, g.Key.CustomerId, Paid = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var lastPay = await db.VetPayments.AsNoTracking().Where(p => p.VetUserId == me && p.CancelledAt == null)
            .GroupBy(p => new { p.HouseholdId, p.CustomerId }).Select(g => new { g.Key.HouseholdId, g.Key.CustomerId, Last = g.Max(p => p.PaidAt) }).ToListAsync(ct);

        var paidBy = paid.ToDictionary(x => (x.HouseholdId, x.CustomerId), x => x.Paid);
        var payBy = lastPay.ToDictionary(x => (x.HouseholdId, x.CustomerId), x => x.Last);
        var parties = await VetPartyResolver.Load(db, me, records.Select(r => r.HouseholdId), records.Select(r => r.CustomerId), ct);
        return records.Select(r =>
        {
            var p = paidBy.GetValueOrDefault((r.HouseholdId, r.CustomerId));
            return new VetBalanceDto(parties.Party(r.HouseholdId, r.CustomerId, revealPhone), r.Count, r.Billed, p, VetCalculator.Outstanding(r.Billed, p), r.Last,
                payBy.TryGetValue((r.HouseholdId, r.CustomerId), out var lp) ? lp : null);
        }).ToList();
    }
}

/// <summary>Müşteri bazında borç/ödeme özeti (kendi müşterilerim: haneler ve üye dışı müşteriler). Telefonlar maskelidir.</summary>
[RequirePermission(Perm.Vet.RecordsView)]
public sealed record ListVetBalancesQuery(string? Search, bool OnlyOutstanding, int Page = 1, int PageSize = 20) : IQuery<VetBalanceListDto>;

internal sealed class ListVetBalancesHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<ListVetBalancesQuery, VetBalanceListDto>
{
    public async Task<VetBalanceListDto> Handle(ListVetBalancesQuery q, CancellationToken ct)
    {
        var all = await VetBalanceLoader.LoadAll(db, user.UserId!.Value, revealPhone: false, ct);
        if (q.OnlyOutstanding) all = all.Where(b => b.Outstanding > 0).ToList();
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            all = all.Where(b => b.Customer.Name.Contains(s, StringComparison.CurrentCultureIgnoreCase)
                || (b.Customer.MemberNo?.Contains(s, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        }
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var ordered = all.OrderByDescending(b => b.Outstanding).ThenBy(b => b.Customer.Name, StringComparer.CurrentCulture).ToList();
        return new VetBalanceListDto(new PagedResult<VetBalanceDto>(ordered.Skip((page - 1) * size).Take(size).ToList(), page, size, ordered.Count),
            ordered.Sum(b => b.Billed), ordered.Sum(b => b.Paid), ordered.Sum(b => b.Outstanding));
    }
}

public sealed record VetBalanceDetailDto(VetBalanceDto Balance, IReadOnlyList<VetRecordSummaryDto> OpenRecords);

/// <summary>Tek müşterinin özeti + açık işlemleri (ödeme dağıtım ekranı için). Telefon açıktır (yalnızca sahibi veteriner).</summary>
[RequirePermission(Perm.Vet.RecordsView)]
public sealed record GetVetBalanceQuery(Guid? HouseholdId, Guid? CustomerId) : IQuery<VetBalanceDetailDto>;

internal sealed class GetVetBalanceValidator : AbstractValidator<GetVetBalanceQuery>
{
    public GetVetBalanceValidator() =>
        RuleFor(x => x).Must(x => (x.HouseholdId is null) != (x.CustomerId is null)).WithMessage("Hane ya da üye dışı müşteriden tam biri verilmelidir.").OverridePropertyName("customer");
}

internal sealed class GetVetBalanceHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<GetVetBalanceQuery, VetBalanceDetailDto>
{
    public async Task<VetBalanceDetailDto> Handle(GetVetBalanceQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var party = await VetAccess.ResolveParty(db, me, q.HouseholdId, q.CustomerId, requireActiveCustomer: false, ct);
        var balance = (await VetBalanceLoader.LoadAll(db, me, revealPhone: true, ct)).FirstOrDefault(b => b.Customer.HouseholdId == party.HouseholdId && b.Customer.CustomerId == party.CustomerId);
        if (balance is null)
        {
            var parties = await VetPartyResolver.Load(db, me, [party.HouseholdId], [party.CustomerId], ct);
            balance = new VetBalanceDto(parties.Party(party.HouseholdId, party.CustomerId, true), 0, 0, 0, 0, null, null);
        }
        var open = await VetPaymentLoader.OpenRecords(db, me, party, ct);
        var ids = open.Select(o => o.RecordId).ToList();
        var records = await db.VetRecords.AsNoTracking().Where(r => ids.Contains(r.Id)).OrderBy(r => r.PerformedAt).ThenBy(r => r.Id).ToListAsync(ct);
        return new VetBalanceDetailDto(balance, await VetRecordLoader.Summaries(db, me, records, revealPhone: true, ct));
    }
}

// =====================================================================================================
// Gelir takibi
// =====================================================================================================

public enum VetIncomeGroupBy { Day, Month }

/// <summary>
/// Bir dönemin satırı. İşlem tarihine göre: <c>ServiceTotal</c> (bakım/hizmet), <c>MedicineTotal</c> (ilaç), <c>Total</c>; <c>Collected</c> o işlemlere dağıtılmış ödemeler
/// (ödemenin kendi tarihi ne olursa olsun), <c>Pending</c> kalan. <c>CashReceived</c> ise ödeme tarihine göre o dönemde ELDEN alınan tutardır (nakit akışı).
/// Tahsilat işlem bazında dağıtıldığından hizmet/ilaç kırılımı yalnızca faturalanan tutarlarda vardır.
/// </summary>
public sealed record VetIncomeRowDto(
    DateOnly PeriodStart, int RecordCount, decimal ServiceTotal, decimal MedicineTotal, decimal Total, decimal Collected, decimal Pending, decimal CashReceived);

public sealed record VetIncomeReportDto(DateOnly From, DateOnly To, VetIncomeGroupBy GroupBy, IReadOnlyList<VetIncomeRowDto> Rows, VetIncomeRowDto Totals);

/// <summary>Dönem bazında kazanç: hizmet ve ilaç ayrı, tahsil edilen / bekleyen. En çok 731 gün; iptal edilmiş işlem/ödemeler sayılmaz.</summary>
[RequirePermission(Perm.Vet.ReportsView)]
public sealed record GetVetIncomeReportQuery(DateOnly From, DateOnly To, VetIncomeGroupBy GroupBy) : IQuery<VetIncomeReportDto>;

internal sealed class GetVetIncomeReportValidator : AbstractValidator<GetVetIncomeReportQuery>
{
    public GetVetIncomeReportValidator()
    {
        RuleFor(x => x.GroupBy).IsInEnum();
        RuleFor(x => x).Must(x => x.From <= x.To).WithMessage("Başlangıç tarihi bitişten sonra olamaz.").OverridePropertyName("from");
        RuleFor(x => x).Must(x => x.To.DayNumber - x.From.DayNumber <= 730).WithMessage("Tarih aralığı en fazla 731 gün olabilir.").OverridePropertyName("to");
    }
}

internal sealed class GetVetIncomeReportHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<GetVetIncomeReportQuery, VetIncomeReportDto>
{
    public async Task<VetIncomeReportDto> Handle(GetVetIncomeReportQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var start = TurkeyTime.StartOfDay(q.From);
        var end = TurkeyTime.StartOfDay(q.To.AddDays(1));
        DateOnly Key(DateTimeOffset at) { var d = TurkeyTime.ToLocalDate(at); return q.GroupBy == VetIncomeGroupBy.Month ? new DateOnly(d.Year, d.Month, 1) : d; }

        var records = await db.VetRecords.AsNoTracking().Where(r => r.VetUserId == me && r.Status == VetRecordStatus.Active && r.PerformedAt >= start && r.PerformedAt < end)
            .Select(r => new { r.Id, r.PerformedAt, r.ServiceTotal, r.MedicineTotal, r.Total }).ToListAsync(ct);
        var paid = await VetAccess.PaidByRecord(db, records.Select(r => r.Id).ToList(), ct);
        var cash = await db.VetPayments.AsNoTracking().Where(p => p.VetUserId == me && p.CancelledAt == null && p.PaidAt >= start && p.PaidAt < end)
            .Select(p => new { p.PaidAt, p.Amount }).ToListAsync(ct);

        var rows = new Dictionary<DateOnly, (int Count, decimal Service, decimal Medicine, decimal Total, decimal Collected, decimal Cash)>();
        foreach (var r in records)
        {
            var k = Key(r.PerformedAt);
            var cur = rows.GetValueOrDefault(k);
            var collected = Math.Min(r.Total, paid.GetValueOrDefault(r.Id));
            rows[k] = (cur.Count + 1, cur.Service + r.ServiceTotal, cur.Medicine + r.MedicineTotal, cur.Total + r.Total, cur.Collected + collected, cur.Cash);
        }
        foreach (var p in cash)
        {
            var k = Key(p.PaidAt);
            var cur = rows.GetValueOrDefault(k);
            rows[k] = (cur.Count, cur.Service, cur.Medicine, cur.Total, cur.Collected, cur.Cash + p.Amount);
        }
        var list = rows.OrderBy(x => x.Key).Select(x => new VetIncomeRowDto(x.Key, x.Value.Count, x.Value.Service, x.Value.Medicine, x.Value.Total, x.Value.Collected,
            x.Value.Total - x.Value.Collected, x.Value.Cash)).ToList();
        var totals = new VetIncomeRowDto(q.From, list.Sum(r => r.RecordCount), list.Sum(r => r.ServiceTotal), list.Sum(r => r.MedicineTotal), list.Sum(r => r.Total),
            list.Sum(r => r.Collected), list.Sum(r => r.Pending), list.Sum(r => r.CashReceived));
        return new VetIncomeReportDto(q.From, q.To, q.GroupBy, list, totals);
    }
}

// =====================================================================================================
// Yaklaşan kontroller
// =====================================================================================================

public sealed record VetUpcomingCheckDto(
    Guid RecordId, DateOnly CheckDate, VetCheckKind CheckKind, VetPartyDto Customer, IReadOnlyList<string> AnimalTags, string Description, bool IsOverdue);

/// <summary>
/// Yaklaşan (ve gecikmiş) kontroller: kendi iptal edilmemiş işlemlerimde sonraki kontrol tarihi [from, to] aralığında olanlar. Varsayılan: bugünden 30 gün sonrasına
/// kadar; gecikmişleri görmek için <c>from</c> geçmişe alınır. Üye dışı müşterilere bildirim gitmez, yalnızca bu listede görünür.
/// </summary>
[RequirePermission(Perm.Vet.RecordsView)]
public sealed record ListVetUpcomingChecksQuery(DateOnly? From, DateOnly? To) : IQuery<IReadOnlyList<VetUpcomingCheckDto>>;

internal sealed class ListVetUpcomingChecksHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : IQueryHandler<ListVetUpcomingChecksQuery, IReadOnlyList<VetUpcomingCheckDto>>
{
    public async Task<IReadOnlyList<VetUpcomingCheckDto>> Handle(ListVetUpcomingChecksQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var today = TurkeyTime.ToLocalDate(time.GetUtcNow());
        var from = q.From ?? today;
        var to = q.To ?? today.AddDays(30);
        if (from > to) throw new ApiException(ApiErrorCodes.BadRequest, "Başlangıç tarihi bitişten sonra olamaz.");
        if (to.DayNumber - from.DayNumber > 366) throw new ApiException(ApiErrorCodes.BadRequest, "Tarih aralığı en fazla 367 gün olabilir.");

        var records = await db.VetRecords.AsNoTracking().Where(r => r.VetUserId == me && r.Status == VetRecordStatus.Active && r.NextCheckDate != null && r.NextCheckDate >= from && r.NextCheckDate <= to)
            .OrderBy(r => r.NextCheckDate).ThenBy(r => r.Id).Take(500).ToListAsync(ct);
        var summaries = await VetRecordLoader.Summaries(db, me, records, revealPhone: false, ct);
        return summaries.Select(s => new VetUpcomingCheckDto(s.Id, s.NextCheckDate!.Value, s.NextCheckKind ?? VetCheckKind.Checkup, s.Customer, s.AnimalTags, s.Description, s.NextCheckDate < today)).ToList();
    }
}
