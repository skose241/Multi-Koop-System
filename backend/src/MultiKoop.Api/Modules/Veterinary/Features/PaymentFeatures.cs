using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Veterinary.Domain;
using MultiKoop.Api.Modules.Veterinary.Services;

namespace MultiKoop.Api.Modules.Veterinary.Features;

public sealed record VetAllocationInput(Guid RecordId, decimal Amount);

public sealed record VetPaymentAllocationDto(Guid RecordId, DateTimeOffset RecordPerformedAt, string RecordDescription, decimal Amount);

public sealed record VetPaymentDto(
    Guid Id, VetPartyDto Customer, DateTimeOffset PaidAt, decimal Amount, VetPaymentMethod Method, string? Note, bool IsCancelled, DateTimeOffset? CancelledAt, string? CancelReason,
    IReadOnlyList<VetPaymentAllocationDto> Allocations, DateTimeOffset CreatedAt);

public sealed record VetPaymentResultDto(VetPaymentDto Payment, bool AlreadyExisted);

internal static class VetPaymentLoader
{
    public static async Task<List<VetPaymentDto>> ToDtos(AppDbContext db, Guid me, IReadOnlyList<VetPayment> payments, bool revealPhone, CancellationToken ct)
    {
        var ids = payments.Select(p => p.Id).ToList();
        var allocs = await db.VetPaymentAllocations.AsNoTracking().Where(a => ids.Contains(a.PaymentId))
            .Join(db.VetRecords, a => a.RecordId, r => r.Id, (a, r) => new { a.PaymentId, a.RecordId, a.Amount, r.PerformedAt, r.Description })
            .ToListAsync(ct);
        var byPayment = allocs.GroupBy(a => a.PaymentId).ToDictionary(g => g.Key,
            g => (IReadOnlyList<VetPaymentAllocationDto>)g.OrderBy(a => a.PerformedAt).ThenBy(a => a.RecordId).Select(a => new VetPaymentAllocationDto(a.RecordId, a.PerformedAt, a.Description, a.Amount)).ToList());
        var parties = await VetPartyResolver.Load(db, me, payments.Select(p => p.HouseholdId), payments.Select(p => p.CustomerId), ct);
        return payments.Select(p => new VetPaymentDto(p.Id, parties.Party(p.HouseholdId, p.CustomerId, revealPhone), p.PaidAt, p.Amount, p.Method, p.Note, p.CancelledAt is not null,
            p.CancelledAt, p.CancelReason, byPayment.GetValueOrDefault(p.Id) ?? [], p.CreatedAt)).ToList();
    }

    public static async Task<VetPayment> LoadMine(AppDbContext db, Guid me, Guid id, CancellationToken ct) =>
        await db.VetPayments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.VetUserId == me, ct) ?? throw VetAccess.NotFound("Ödeme");

    /// <summary>Müşterinin açık (iptal edilmemiş, kalan borcu olan) işlemleri: ödeme dağıtımının tek kaynağı.</summary>
    public static async Task<List<OpenVetRecord>> OpenRecords(AppDbContext db, Guid me, VetParty party, CancellationToken ct)
    {
        var q = db.VetRecords.AsNoTracking().Where(r => r.VetUserId == me && r.Status == VetRecordStatus.Active && r.Total > 0);
        q = party.HouseholdId is { } h ? q.Where(r => r.HouseholdId == h) : q.Where(r => r.CustomerId == party.CustomerId);
        var records = await q.Select(r => new { r.Id, r.PerformedAt, r.Total }).ToListAsync(ct);
        var paid = await VetAccess.PaidByRecord(db, records.Select(r => r.Id).ToList(), ct);
        return records.Select(r => new OpenVetRecord(r.Id, r.PerformedAt, VetCalculator.Outstanding(r.Total, paid.GetValueOrDefault(r.Id))))
            .Where(r => r.Outstanding > 0).ToList();
    }
}

/// <summary>
/// Elden ödeme kaydı. Ödeme TAMAMEN işlemlere dağıtılır: <c>Allocations</c> verilirse (toplamı tutara eşit) kullanıcının dağıtımı, verilmezse en eski
/// ödenmemiş işlemden başlayarak otomatik dağıtım. Fazla ödeme/alacak bakiyesi YOKTUR: tutar açık borcun toplamını aşarsa 409
/// <c>vet_payment_exceeds_balance</c>. <c>RequestId</c> ile idempotent (aynı istek aynı veriyle tekrarlanırsa mevcut ödeme, <c>alreadyExisted</c>; farklı veriyle 409).
/// Müşteri bazında advisory kilit altında işlenir (eşzamanlı ödemeler aynı borcu iki kez kapatamaz). Cari hesaba YAZILMAZ.
/// </summary>
[RequirePermission(Perm.Vet.MarkPaid)]
public sealed record RecordVetPaymentCommand(
    Guid RequestId, Guid? HouseholdId, Guid? CustomerId, decimal Amount, DateTimeOffset? PaidAt, VetPaymentMethod Method, string? Note,
    IReadOnlyList<VetAllocationInput>? Allocations) : ICommand<VetPaymentResultDto>, IOnBehalfOfHousehold
{
    public Guid? OnBehalfOfHouseholdId => HouseholdId;
}

internal sealed class RecordVetPaymentValidator : AbstractValidator<RecordVetPaymentCommand>
{
    public RecordVetPaymentValidator(TimeProvider time)
    {
        RuleFor(x => x.RequestId).NotEmpty().WithMessage("İstek kimliği (UUID) gerekli.");
        RuleFor(x => x).Must(x => (x.HouseholdId is null) != (x.CustomerId is null)).WithMessage("Müşteri olarak hane ya da üye dışı müşteriden tam biri seçilmelidir.").OverridePropertyName("customer");
        RuleFor(x => x.Amount).GreaterThan(0m).LessThanOrEqualTo(VetLimits.MaxPaymentAmount).Must(Money.IsCents).WithMessage("Tutar en fazla kuruş (2 ondalık) hassasiyetinde olmalı.");
        RuleFor(x => x.Method).IsInEnum();
        RuleFor(x => x.Note).MaximumLength(300);
        RuleFor(x => x.PaidAt).Must(p => p is null || (p <= time.GetUtcNow().AddMinutes(VetLimits.ClockSkewMinutes) && p >= new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero)))
            .WithMessage("Ödeme zamanı gelecekte ya da 2000 yılından önce olamaz.");
        RuleFor(x => x.Allocations).Must(a => a is null || (a.Count <= VetLimits.MaxAllocations && a.All(i => i is not null)))
            .WithMessage($"Dağıtım listesi en fazla {VetLimits.MaxAllocations} öğe içerebilir ve boş öğe içeremez.");
    }
}

internal sealed class RecordVetPaymentHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<RecordVetPaymentCommand, VetPaymentResultDto>
{
    public async Task<VetPaymentResultDto> Handle(RecordVetPaymentCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var requested = new VetParty(c.HouseholdId, c.CustomerId);
        await VetAccess.LockParty(db, me, requested, ct);

        // Idempotency kilit altında: tekrar eden istek (borç artık kapanmış olsa bile) ilk sonucu görür.
        var hash = VetRequestHash.ForPayment(c);
        var existing = await db.VetPayments.AsNoTracking().FirstOrDefaultAsync(p => p.VetUserId == me && p.RequestId == c.RequestId, ct);
        if (existing is not null)
        {
            if (existing.RequestHash != hash)
                throw new ApiException(ApiErrorCodes.ClientIdReused, "Bu istek kimliği farklı bir ödemeyle kullanılmış.", StatusCodes.Status409Conflict);
            return new VetPaymentResultDto((await VetPaymentLoader.ToDtos(db, me, [existing], true, ct))[0], true);
        }

        var party = await VetAccess.ResolveParty(db, me, c.HouseholdId, c.CustomerId, requireActiveCustomer: false, ct);
        var open = await VetPaymentLoader.OpenRecords(db, me, party, ct);
        var result = c.Allocations is { Count: > 0 } req
            ? VetPaymentAllocator.Explicit(open, req.Select(a => new VetAllocation(a.RecordId, a.Amount)).ToList(), c.Amount)
            : VetPaymentAllocator.Auto(open, c.Amount);
        if (!result.IsOk) throw ToException(result.Error, open.Sum(o => o.Outstanding));

        var now = time.GetUtcNow();
        var payment = new VetPayment
        {
            Id = Guid.CreateVersion7(), VetUserId = me, HouseholdId = party.HouseholdId, CustomerId = party.CustomerId, PaidAt = (c.PaidAt ?? now).ToUniversalTime(), Amount = c.Amount,
            Method = c.Method, Note = CreateAnimalHandler.Clean(c.Note), RequestId = c.RequestId, RequestHash = hash, CreatedAt = now,
        };
        db.VetPayments.Add(payment);
        foreach (var a in result.Allocations)
            db.VetPaymentAllocations.Add(new VetPaymentAllocation { Id = Guid.CreateVersion7(), PaymentId = payment.Id, RecordId = a.RecordId, Amount = a.Amount });
        await db.SaveChangesAsync(ct);
        return new VetPaymentResultDto((await VetPaymentLoader.ToDtos(db, me, [payment], true, ct))[0], false);
    }

    private static ApiException ToException(VetAllocationError error, decimal outstanding) => error switch
    {
        VetAllocationError.ExceedsBalance => new ApiException(ApiErrorCodes.VetPaymentExceedsBalance,
            $"Ödeme tutarı açık borcun ({outstanding:N2}) üzerinde; fazla ödeme kabul edilmez.", StatusCodes.Status409Conflict),
        VetAllocationError.SumMismatch => new ApiException(ApiErrorCodes.BadRequest, "Dağıtım tutarlarının toplamı ödeme tutarına eşit olmalıdır."),
        VetAllocationError.UnknownRecord => new ApiException(ApiErrorCodes.BadRequest, "Dağıtım, bu müşterinin açık olmayan (iptal, ödenmiş ya da başka müşterinin) bir işlemine yapılmış."),
        VetAllocationError.ExceedsRecordOutstanding => new ApiException(ApiErrorCodes.BadRequest, "Bir işleme, kalan borcundan fazla tutar dağıtılamaz."),
        _ => new ApiException(ApiErrorCodes.BadRequest, "Dağıtım geçersiz: tutarlar pozitif ve kuruş hassasiyetinde olmalı, aynı işlem iki kez verilmemeli."),
    };
}

/// <summary>Ödemeyi gerekçeyle iptal eder: dağıtımları geri alınır (işlemler yeniden ödenmemiş/kısmen görünür). Zaten iptal edilmişse sonucu döner.</summary>
[RequirePermission(Perm.Vet.MarkPaid)]
public sealed record CancelVetPaymentCommand(Guid Id, string Reason) : ICommand<VetPaymentDto>;

internal sealed class CancelVetPaymentValidator : AbstractValidator<CancelVetPaymentCommand>
{
    public CancelVetPaymentValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().WithMessage("İptal gerekçesi zorunludur.").MinimumLength(3).MaximumLength(300);
    }
}

internal sealed class CancelVetPaymentHandler(AppDbContext db, ICurrentUser user, TimeProvider time, IAuditContext audit) : ICommandHandler<CancelVetPaymentCommand, VetPaymentDto>
{
    public async Task<VetPaymentDto> Handle(CancelVetPaymentCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await VetPaymentLoader.LoadMine(db, me, c.Id, ct);
        audit.OnBehalfOfHouseholdId = head.HouseholdId;
        await VetAccess.LockParty(db, me, new VetParty(head.HouseholdId, head.CustomerId), ct);

        var payment = await db.VetPayments.FirstAsync(p => p.Id == c.Id, ct);
        if (payment.CancelledAt is null)
        {
            payment.CancelledAt = time.GetUtcNow(); payment.CancelledByUserId = me; payment.CancelReason = c.Reason.Trim();
            await db.SaveChangesAsync(ct);
        }
        return (await VetPaymentLoader.ToDtos(db, me, [payment], true, ct))[0];
    }
}

public sealed record VetPaymentTotalsDto(int Count, decimal Amount);

public sealed record VetPaymentListDto(PagedResult<VetPaymentDto> Payments, VetPaymentTotalsDto Totals);

/// <summary>Kendi ödemelerim: tarih aralığı ve müşteri süzgeçli; toplam iptal edilmemiş ödemelerdir. Telefonlar maskelidir.</summary>
[RequirePermission(Perm.Vet.RecordsView, Perm.Vet.MarkPaid)]
public sealed record ListVetPaymentsQuery(DateOnly? From, DateOnly? To, Guid? HouseholdId, Guid? CustomerId, bool IncludeCancelled, int Page = 1, int PageSize = 20) : IQuery<VetPaymentListDto>;

internal sealed class ListVetPaymentsHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<ListVetPaymentsQuery, VetPaymentListDto>
{
    public async Task<VetPaymentListDto> Handle(ListVetPaymentsQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        if (q.From is { } f && q.To is { } t && f > t) throw new ApiException(ApiErrorCodes.BadRequest, "Başlangıç tarihi bitişten sonra olamaz.");
        var query = db.VetPayments.AsNoTracking().Where(p => p.VetUserId == me);
        if (q.From is { } from) { var start = TurkeyTime.StartOfDay(from); query = query.Where(p => p.PaidAt >= start); }
        if (q.To is { } to) { var end = TurkeyTime.StartOfDay(to.AddDays(1)); query = query.Where(p => p.PaidAt < end); }
        if (q.HouseholdId is { } h) query = query.Where(p => p.HouseholdId == h);
        if (q.CustomerId is { } cid) query = query.Where(p => p.CustomerId == cid);
        if (!q.IncludeCancelled) query = query.Where(p => p.CancelledAt == null);

        var active = query.Where(p => p.CancelledAt == null);
        var totals = new VetPaymentTotalsDto(await active.CountAsync(ct), await active.SumAsync(p => (decimal?)p.Amount, ct) ?? 0m);
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var count = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(p => p.PaidAt).ThenByDescending(p => p.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new VetPaymentListDto(new PagedResult<VetPaymentDto>(await VetPaymentLoader.ToDtos(db, me, rows, revealPhone: false, ct), page, size, count), totals);
    }
}

[RequirePermission(Perm.Vet.RecordsView, Perm.Vet.MarkPaid)]
public sealed record GetVetPaymentQuery(Guid Id) : IQuery<VetPaymentDto>;

internal sealed class GetVetPaymentHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<GetVetPaymentQuery, VetPaymentDto>
{
    public async Task<VetPaymentDto> Handle(GetVetPaymentQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var payment = await VetPaymentLoader.LoadMine(db, me, q.Id, ct);
        return (await VetPaymentLoader.ToDtos(db, me, [payment], true, ct))[0];
    }
}
