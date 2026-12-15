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
using MultiKoop.Api.Modules.Cash.Domain;

namespace MultiKoop.Api.Modules.Cash.Features;

/// <param name="AdvanceMemberNo">Avans ödemesinde ödenen hanenin üye no'su ve adı (kasa dökümünde "kime" görünsün).</param>
public sealed record CashMovementDto(
    Guid Id, CashMovementType Type, CashDirection Direction, decimal Amount, string? Description, Guid? AdvanceRequestId,
    string? AdvanceMemberNo, string? AdvanceHouseholdName, string? CreatedByName, DateTimeOffset CreatedAt);

/// <param name="ExpectedAmount">Açık günde canlı hesap (açılış + girişler - çıkışlar); kapalı günde kapanışta sabitlenen değer.</param>
/// <param name="Difference">Yalnızca kapalı günde: sayılan - beklenen (negatif eksik, pozitif fazla).</param>
/// <param name="OpeningDifference">Açılış tutarı - önceki kapanışın sayılan tutarı (ilk gün null); engel değildir, gün raporunda görünür.</param>
public sealed record CashDayDto(
    Guid Id, DateOnly BusinessDate, CashDayStatus Status, decimal OpeningAmount, string? OpeningNote, string? OpenedByName, DateTimeOffset OpenedAt,
    decimal AdvancePayoutsTotal, decimal AdvanceReversalsTotal, decimal ManualInTotal, decimal ManualOutTotal, int MovementCount, decimal ExpectedAmount,
    decimal? CountedAmount, decimal? Difference, string? ClosingNote, string? ClosedByName, DateTimeOffset? ClosedAt,
    decimal? PreviousClosingAmount, decimal? OpeningDifference);

public sealed record CashDayDetailDto(CashDayDto Day, IReadOnlyList<CashMovementDto> Movements);

/// <param name="Open">Açık kasa günü (yoksa null).</param>
/// <param name="SuggestedOpeningAmount">Yeni gün açılırken önerilen açılış: son kapanan günün sayılan tutarı (hiç yoksa null).</param>
public sealed record CurrentCashDto(CashDayDetailDto? Open, decimal? SuggestedOpeningAmount);

public sealed record RecordCashMovementResultDto(CashMovementDto Movement, bool AlreadyExisted, decimal ExpectedAmount);

internal static class CashMapper
{
    public static async Task<CashDayDetailDto> Detail(AppDbContext db, CashDay day, CancellationToken ct)
    {
        var movements = await db.CashMovements.AsNoTracking().Where(m => m.CashDayId == day.Id).OrderBy(m => m.CreatedAt).ThenBy(m => m.Id).ToListAsync(ct);
        var dtos = await ToDtos(db, movements, ct);
        return new CashDayDetailDto(await Summary(db, day, movements, ct), dtos);
    }

    public static async Task<List<CashMovementDto>> ToDtos(AppDbContext db, IReadOnlyList<CashMovement> movements, CancellationToken ct)
    {
        var uIds = movements.Select(m => m.CreatedByUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var aIds = movements.Where(m => m.AdvanceRequestId != null).Select(m => m.AdvanceRequestId!.Value).ToList();
        var advances = await db.AdvanceRequests.AsNoTracking().Where(a => aIds.Contains(a.Id))
            .Join(db.Households, a => a.HouseholdId, h => h.Id, (a, h) => new { a.Id, h.MemberNo, h.DisplayName }).ToDictionaryAsync(x => x.Id, ct);
        return movements.Select(m => new CashMovementDto(m.Id, m.Type, m.Direction, m.Amount, m.Description, m.AdvanceRequestId,
            m.AdvanceRequestId is { } a ? advances.GetValueOrDefault(a)?.MemberNo : null, m.AdvanceRequestId is { } b ? advances.GetValueOrDefault(b)?.DisplayName : null,
            names.GetValueOrDefault(m.CreatedByUserId), m.CreatedAt)).ToList();
    }

    public static async Task<CashDayDto> Summary(AppDbContext db, CashDay day, IReadOnlyList<CashMovement> movements, CancellationToken ct)
    {
        var uIds = new[] { day.OpenedByUserId, day.ClosedByUserId ?? day.OpenedByUserId }.Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var expected = day.ExpectedAmount ?? CashRules.Expected(day.OpeningAmount, movements.Select(m => (m.Direction, m.Amount)));
        return new CashDayDto(day.Id, day.BusinessDate, day.Status, day.OpeningAmount, day.OpeningNote, names.GetValueOrDefault(day.OpenedByUserId), day.OpenedAt,
            movements.Where(m => m.Type == CashMovementType.AdvancePayout).Sum(m => m.Amount),
            movements.Where(m => m.Type == CashMovementType.AdvanceReversal).Sum(m => m.Amount),
            movements.Where(m => m.Type == CashMovementType.ManualIn).Sum(m => m.Amount),
            movements.Where(m => m.Type == CashMovementType.ManualOut).Sum(m => m.Amount),
            movements.Count, expected, day.CountedAmount, day.Difference, day.ClosingNote,
            day.ClosedByUserId is { } c ? names.GetValueOrDefault(c) : null, day.ClosedAt, day.PreviousClosingAmount, day.OpeningDifference);
    }

    public static ApiException NotOpen() =>
        new(ApiErrorCodes.CashDayNotOpen, "Açık kasa günü yok; önce kasa gününü açın.", StatusCodes.Status409Conflict);
}

// ---- Gün açma ----
/// <summary>
/// Kasa gününü açar (gün açılış sayımı). Tek fiziksel kasa: zaten açık bir gün varsa 409 <c>cash_day_already_open</c>. Açılış tutarı kasadaki sayılan nakittir
/// (0 olabilir); önceki kapanıştan farklıysa da kabul edilir (sayım gerçektir) — önerilen tutar <c>suggestedOpeningAmount</c> ile verilir.
/// </summary>
[RequirePermission(Perm.Cash.DayManage)]
public sealed record OpenCashDayCommand(decimal OpeningAmount, string? Note) : ICommand<CashDayDetailDto>;

internal sealed class OpenCashDayValidator : AbstractValidator<OpenCashDayCommand>
{
    public OpenCashDayValidator(IOptions<CashOptions> options)
    {
        RuleFor(x => x.OpeningAmount).Must(a => CashRules.ValidateBalanceAmount(a, options.Value.MaxAmount) is null)
            .WithMessage(x => CashRules.ValidateBalanceAmount(x.OpeningAmount, options.Value.MaxAmount) ?? "");
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

internal sealed class OpenCashDayHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<OpenCashDayCommand, CashDayDetailDto>
{
    public async Task<CashDayDetailDto> Handle(OpenCashDayCommand c, CancellationToken ct)
    {
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.CashDesk, ct);
        if (await db.CashDays.AnyAsync(d => d.Status == CashDayStatus.Open, ct))
            throw new ApiException(ApiErrorCodes.CashDayAlreadyOpen, "Zaten açık bir kasa günü var; yeni gün açmadan önce onu kapatın.", StatusCodes.Status409Conflict);
        var now = time.GetUtcNow();
        var previousCounted = await db.CashDays.AsNoTracking().Where(d => d.Status == CashDayStatus.Closed).OrderByDescending(d => d.ClosedAt).Select(d => d.CountedAmount).FirstOrDefaultAsync(ct);
        var day = new CashDay
        {
            Id = Guid.CreateVersion7(), BusinessDate = TurkeyTime.ToLocalDate(now), Status = CashDayStatus.Open, OpeningAmount = c.OpeningAmount,
            PreviousClosingAmount = previousCounted, OpeningDifference = CashRules.OpeningDifference(c.OpeningAmount, previousCounted),
            OpeningNote = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim(), OpenedByUserId = user.UserId!.Value, OpenedAt = now,
        };
        db.CashDays.Add(day);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return await CashMapper.Detail(db, day, ct);
    }
}

// ---- Elle giriş/çıkış ----
/// <summary>
/// Kasaya elle giriş (<c>ManualIn</c>) ya da çıkış (<c>ManualOut</c>) kaydeder; açıklama zorunludur. Açık kasa günü gerekir. Hareketler yalnızca eklenir
/// (yanlış giriş ters yönlü yeni hareketle düzeltilir). İstemci UUID'si idempotent: aynı UUID + aynı veri = mevcut hareket, farklı veri = 409.
/// </summary>
[RequirePermission(Perm.Cash.MovementCreate)]
public sealed record RecordCashMovementCommand(Guid ClientId, CashMovementType Type, decimal Amount, string Description) : ICommand<RecordCashMovementResultDto>;

internal sealed class RecordCashMovementValidator : AbstractValidator<RecordCashMovementCommand>
{
    public RecordCashMovementValidator(IOptions<CashOptions> options)
    {
        RuleFor(x => x.ClientId).NotEmpty().WithMessage("İstemci kimliği (UUID) gerekli.");
        RuleFor(x => x.Type).Must(t => t is CashMovementType.ManualIn or CashMovementType.ManualOut).WithMessage("Elle hareket yalnızca ManualIn ya da ManualOut olabilir (avans ödemesi kasaya otomatik yazılır).");
        RuleFor(x => x.Amount).Must(a => CashRules.ValidateMovementAmount(a, options.Value.MaxAmount) is null)
            .WithMessage(x => CashRules.ValidateMovementAmount(x.Amount, options.Value.MaxAmount) ?? "");
        RuleFor(x => x.Description).Must(d => CashRules.ValidateManualDescription(d) is null).WithMessage(x => CashRules.ValidateManualDescription(x.Description) ?? "");
    }
}

internal sealed class RecordCashMovementHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<RecordCashMovementCommand, RecordCashMovementResultDto>
{
    public async Task<RecordCashMovementResultDto> Handle(RecordCashMovementCommand c, CancellationToken ct)
    {
        var description = c.Description.Trim();
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.CashDesk, ct);

        var existing = await db.CashMovements.AsNoTracking().FirstOrDefaultAsync(m => m.ClientId == c.ClientId, ct);
        if (existing is not null)
        {
            if (existing.Type != c.Type || existing.Amount != c.Amount || existing.Description != description)
                throw new ApiException(ApiErrorCodes.ClientIdReused, "Bu istemci kimliği farklı bir kasa hareketi için kullanılmış; yeni bir kimlikle gönderin.", StatusCodes.Status409Conflict);
            var day0 = await db.CashDays.AsNoTracking().FirstAsync(d => d.Id == existing.CashDayId, ct);
            var all0 = await db.CashMovements.AsNoTracking().Where(m => m.CashDayId == day0.Id).Select(m => new { m.Direction, m.Amount }).ToListAsync(ct);
            return new RecordCashMovementResultDto((await CashMapper.ToDtos(db, [existing], ct))[0], true,
                day0.ExpectedAmount ?? CashRules.Expected(day0.OpeningAmount, all0.Select(m => (m.Direction, m.Amount))));
        }

        var day = await db.CashDays.AsNoTracking().FirstOrDefaultAsync(d => d.Status == CashDayStatus.Open, ct) ?? throw CashMapper.NotOpen();
        if (CashRules.IsStale(day.BusinessDate, TurkeyTime.ToLocalDate(time.GetUtcNow())))
            throw new ApiException(ApiErrorCodes.CashDayStale, "Açık kasa günü bugüne ait değil; önce önceki kasa gününü kapatıp bugünü açın.", StatusCodes.Status409Conflict);
        if (c.Type == CashMovementType.ManualOut)
        {
            var current = await db.CashMovements.AsNoTracking().Where(m => m.CashDayId == day.Id).Select(m => new { m.Direction, m.Amount }).ToListAsync(ct);
            var expectedNow = CashRules.Expected(day.OpeningAmount, current.Select(m => (m.Direction, m.Amount)));
            if (!CashRules.CanPayOut(expectedNow, c.Amount))
                throw new ApiException(ApiErrorCodes.CashInsufficient, $"Kasadaki beklenen nakit ({expectedNow:N2} TL) çıkış tutarından az; çıkış kaydedilemez.", StatusCodes.Status409Conflict);
        }
        var movement = new CashMovement
        {
            Id = Guid.CreateVersion7(), ClientId = c.ClientId, CashDayId = day.Id, Type = c.Type, Direction = CashRules.DirectionOf(c.Type), Amount = c.Amount,
            Description = description, CreatedByUserId = user.UserId!.Value, CreatedAt = time.GetUtcNow(),
        };
        db.CashMovements.Add(movement);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        var movements = await db.CashMovements.AsNoTracking().Where(m => m.CashDayId == day.Id).Select(m => new { m.Direction, m.Amount }).ToListAsync(ct);
        return new RecordCashMovementResultDto((await CashMapper.ToDtos(db, [movement], ct))[0], false,
            CashRules.Expected(day.OpeningAmount, movements.Select(m => (m.Direction, m.Amount))));
    }
}

// ---- Gün kapanışı ----
/// <summary>
/// Kasa gününü kapatır (gün sonu sayımı): sayılan tutar ile beklenen (açılış + girişler - çıkışlar) farkı kaydedilir. Kapanan gün ve hareketleri değiştirilemez.
/// Fark sıfır değilse de kapanır (fark raporlanır); kapanış sırasında gelen hareketlerle yarışmaz (tek kasa kilidi).
/// </summary>
[RequirePermission(Perm.Cash.DayManage)]
public sealed record CloseCashDayCommand(Guid DayId, decimal CountedAmount, string? Note) : ICommand<CashDayDetailDto>;

internal sealed class CloseCashDayValidator : AbstractValidator<CloseCashDayCommand>
{
    public CloseCashDayValidator(IOptions<CashOptions> options)
    {
        RuleFor(x => x.DayId).NotEmpty();
        RuleFor(x => x.CountedAmount).Must(a => CashRules.ValidateBalanceAmount(a, options.Value.MaxAmount) is null)
            .WithMessage(x => CashRules.ValidateBalanceAmount(x.CountedAmount, options.Value.MaxAmount) ?? "");
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

internal sealed class CloseCashDayHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<CloseCashDayCommand, CashDayDetailDto>
{
    public async Task<CashDayDetailDto> Handle(CloseCashDayCommand c, CancellationToken ct)
    {
        if (!await db.CashDays.AnyAsync(d => d.Id == c.DayId, ct)) throw new ApiException(ApiErrorCodes.NotFound, "Kasa günü bulunamadı.", StatusCodes.Status404NotFound);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.CashDesk, ct);
        var day = await db.CashDays.FirstAsync(d => d.Id == c.DayId, ct); // kilitten SONRA taze okuma
        if (day.Status != CashDayStatus.Open)
            throw new ApiException(ApiErrorCodes.CashDayNotOpen, "Bu kasa günü zaten kapalı; kapanan gün değiştirilemez.", StatusCodes.Status409Conflict);

        var movements = await db.CashMovements.AsNoTracking().Where(m => m.CashDayId == day.Id).Select(m => new { m.Direction, m.Amount }).ToListAsync(ct);
        var expected = CashRules.Expected(day.OpeningAmount, movements.Select(m => (m.Direction, m.Amount)));
        day.ExpectedAmount = expected;
        day.CountedAmount = c.CountedAmount;
        day.Difference = CashRules.Difference(c.CountedAmount, expected);
        day.ClosingNote = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim();
        day.ClosedByUserId = user.UserId!.Value;
        day.ClosedAt = time.GetUtcNow();
        day.Status = CashDayStatus.Closed;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return await CashMapper.Detail(db, day, ct);
    }
}

// ---- Sorgular ----
/// <summary>Açık kasa günü ve hareketleri (yoksa null) + yeni gün için önerilen açılış tutarı. Kasayı işletenler ve kasa raporunu görenler görür.</summary>
[RequirePermission(Perm.Cash.ReportView, Perm.Cash.DayManage, Perm.Cash.MovementCreate)]
public sealed record GetCurrentCashDayQuery : IQuery<CurrentCashDto>;

internal sealed class GetCurrentCashDayHandler(AppDbContext db) : IQueryHandler<GetCurrentCashDayQuery, CurrentCashDto>
{
    public async Task<CurrentCashDto> Handle(GetCurrentCashDayQuery q, CancellationToken ct)
    {
        var open = await db.CashDays.AsNoTracking().FirstOrDefaultAsync(d => d.Status == CashDayStatus.Open, ct);
        var lastCounted = await db.CashDays.AsNoTracking().Where(d => d.Status == CashDayStatus.Closed).OrderByDescending(d => d.ClosedAt).Select(d => d.CountedAmount).FirstOrDefaultAsync(ct);
        return new CurrentCashDto(open is null ? null : await CashMapper.Detail(db, open, ct), lastCounted);
    }
}

/// <summary>Kasa günleri (yeniden eskiye; tarih ve durum süzgeçli): açılış, hareket toplamları, beklenen, sayılan, fark.</summary>
[RequirePermission(Perm.Cash.ReportView, Perm.Cash.DayManage)]
public sealed record ListCashDaysQuery(DateOnly? From, DateOnly? To, CashDayStatus? Status, int Page = 1, int PageSize = 31) : IQuery<PagedResult<CashDayDto>>;

internal sealed class ListCashDaysHandler(AppDbContext db) : IQueryHandler<ListCashDaysQuery, PagedResult<CashDayDto>>
{
    public async Task<PagedResult<CashDayDto>> Handle(ListCashDaysQuery q, CancellationToken ct)
    {
        var query = db.CashDays.AsNoTracking().AsQueryable();
        if (q.From is { } from) query = query.Where(d => d.BusinessDate >= from);
        if (q.To is { } to) query = query.Where(d => d.BusinessDate <= to);
        if (q.Status is { } s) query = query.Where(d => d.Status == s);
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var days = await query.OrderByDescending(d => d.OpenedAt).ThenByDescending(d => d.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var ids = days.Select(d => d.Id).ToList();
        var movements = await db.CashMovements.AsNoTracking().Where(m => ids.Contains(m.CashDayId)).ToListAsync(ct);
        var byDay = movements.GroupBy(m => m.CashDayId).ToDictionary(g => g.Key, g => (IReadOnlyList<CashMovement>)g.ToList());
        var items = new List<CashDayDto>();
        foreach (var d in days) items.Add(await CashMapper.Summary(db, d, byDay.GetValueOrDefault(d.Id) ?? [], ct));
        return new PagedResult<CashDayDto>(items, page, size, total);
    }
}

/// <summary>Kasa günü raporu: gün özeti ve tüm hareketler (avans ödemelerinde ödenen hane dahil).</summary>
[RequirePermission(Perm.Cash.ReportView, Perm.Cash.DayManage)]
public sealed record GetCashDayQuery(Guid DayId) : IQuery<CashDayDetailDto>;

internal sealed class GetCashDayHandler(AppDbContext db) : IQueryHandler<GetCashDayQuery, CashDayDetailDto>
{
    public async Task<CashDayDetailDto> Handle(GetCashDayQuery q, CancellationToken ct)
    {
        var day = await db.CashDays.AsNoTracking().FirstOrDefaultAsync(d => d.Id == q.DayId, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Kasa günü bulunamadı.", StatusCodes.Status404NotFound);
        return await CashMapper.Detail(db, day, ct);
    }
}
