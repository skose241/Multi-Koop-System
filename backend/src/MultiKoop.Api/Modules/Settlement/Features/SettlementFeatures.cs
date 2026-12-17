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
using MultiKoop.Api.Modules.Ledger.Features;
using MultiKoop.Api.Modules.Ledger.Services;
using MultiKoop.Api.Modules.Reservations.Domain;
using MultiKoop.Api.Modules.Settlement.Domain;

namespace MultiKoop.Api.Modules.Settlement.Features;

// ---- DTO'lar ----
public sealed record PeriodListItemDto(PeriodDto Period, bool HasEnded, bool IsCurrent, SettlementRunStatus? RunStatus, int? RunRevision);

/// <param name="IsDefault">Kooperatif henüz ayar girmedi; yapılandırmadaki varsayılan kullanılıyor.</param>
/// <param name="NextPeriodStart">Henüz oluşmamış bir sonraki dönemin (bugünkü ayara göre) başlangıcı: ayar değişikliği bunu etkiler, mevcut dönemleri etkilemez.</param>
/// <param name="NextPeriodStart">Sonraki (henüz oluşmamış) dönemin başı; <c>previewStartDay</c> verilmişse o gün için hesaplanır (kaydedilmez).</param>
/// <param name="PreviewStartDay">Önizleme için istenen başlangıç günü; verilmediyse null (diğer alanlar kayıtlı ayara göredir).</param>
public sealed record PeriodSettingsDto(int StartDay, bool IsDefault, DateTimeOffset? UpdatedAt, PeriodDto? CurrentPeriod, DateOnly NextPeriodStart, DateOnly NextPeriodEnd, int? PreviewStartDay = null);

public sealed record SettlementTotalsDto(
    int HouseholdCount, decimal CarryIn, decimal MilkEarnings, decimal Deductions, decimal Payouts, decimal ClosingBalance,
    decimal TotalPayable, decimal TotalReceivable);

/// <summary>Dönem içinde başlamış, bitişi geçmiş ama kullanım saati hâlâ girilmemiş (Onaylı) su/makine rezervasyonu.</summary>
public sealed record UnenteredReservationDto(
    Guid ReservationId, ResourceKind Kind, string ResourceName, Guid HouseholdId, string MemberNo, string HouseholdName, DateTimeOffset StartAt, DateTimeOffset EndAt);

/// <param name="Count">Toplam sayı; <paramref name="Items"/> en çok 200 kayıt içerir.</param>
public sealed record UnenteredUsageWarningDto(int Count, IReadOnlyList<UnenteredReservationDto> Items);

/// <param name="UnenteredUsage">UYARI (engellemez): taslakta, dönemde bitmiş ama kullanım saati girilmemiş su/makine rezervasyonları; dönem kapandıktan sonra girilenler "geç girilen kullanım" olarak sonraki döneme yazılır.</param>
/// <param name="IsStale">Yalnızca taslakta: taslak hazırlandıktan sonra defterde değişiklik olmuş (onay öncesi yeniden hazırlayın).</param>
public sealed record SettlementRunDto(
    Guid Id, PeriodDto Period, SettlementRunStatus Status, int Revision, DateTimeOffset PreparedAt, string? PreparedByName,
    DateTimeOffset? ApprovedAt, string? ApprovedByName, bool IsStale, SettlementTotalsDto Totals, UnenteredUsageWarningDto UnenteredUsage);

public sealed record SettlementLineDto(
    Guid HouseholdId, string MemberNo, string DisplayName, decimal CarryIn, decimal MilkEarnings, decimal Deductions, decimal Payouts, decimal ClosingBalance);

public sealed record SettlementDetailDto(SettlementRunDto Run, PagedResult<SettlementLineDto> Lines);

internal static class SettlementMapping
{
    public static HouseholdSettlement ToCalc(SettlementLine l) =>
        new(l.HouseholdId, l.CarryIn, l.MilkEarnings, l.Deductions, l.Payouts, l.ClosingBalance);

    public static SettlementTotalsDto Totals(IReadOnlyCollection<SettlementLine> lines) => new(
        lines.Count, lines.Sum(l => l.CarryIn), lines.Sum(l => l.MilkEarnings), lines.Sum(l => l.Deductions), lines.Sum(l => l.Payouts),
        lines.Sum(l => l.ClosingBalance), lines.Where(l => l.ClosingBalance > 0).Sum(l => l.ClosingBalance),
        lines.Where(l => l.ClosingBalance < 0).Sum(l => -l.ClosingBalance));

    public static bool IsStale(IReadOnlyCollection<SettlementLine> lines, IReadOnlyList<HouseholdSettlement> fresh)
    {
        if (lines.Count != fresh.Count) return true;
        var byId = fresh.ToDictionary(f => f.HouseholdId);
        return lines.Any(l => !byId.TryGetValue(l.HouseholdId, out var f) || !SettlementCalculator.SameFigures(ToCalc(l), f));
    }

    public static async Task<SettlementRunDto> RunDto(AppDbContext db, SettlementRun run, SettlementPeriod period, bool isStale, DateTimeOffset now, CancellationToken ct)
    {
        var ids = new[] { run.PreparedByUserId, run.ApprovedByUserId }.Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        return new SettlementRunDto(run.Id, LedgerAccess.ToDto(period), run.Status, run.Revision, run.PreparedAt,
            run.PreparedByUserId is { } p ? names.GetValueOrDefault(p) : null, run.ApprovedAt, run.ApprovedByUserId is { } a ? names.GetValueOrDefault(a) : null,
            isStale, Totals(run.Lines), run.Status == SettlementRunStatus.Draft ? await UnenteredUsage(db, period, now, ct) : new UnenteredUsageWarningDto(0, []));
    }

    /// <summary>Dönemde başlayıp bitişi geçmiş, hâlâ Onaylı (kullanımı girilmemiş) rezervasyonlar. Hakediş hazırlamayı/onayı engellemez; yalnızca uyarıdır.</summary>
    public static async Task<UnenteredUsageWarningDto> UnenteredUsage(AppDbContext db, SettlementPeriod period, DateTimeOffset now, CancellationToken ct)
    {
        var from = TurkeyTime.StartOfDay(period.StartDate);
        var to = TurkeyTime.StartOfDay(period.EndDate.AddDays(1));
        var query = db.Reservations.AsNoTracking().Where(r => r.Status == ReservationStatus.Approved && r.StartAt >= from && r.StartAt < to && r.EndAt <= now);
        var count = await query.CountAsync(ct);
        var rows = await query.OrderBy(r => r.StartAt).ThenBy(r => r.Id).Take(200)
            .Join(db.Households, r => r.HouseholdId, h => h.Id, (r, h) => new { r.Id, r.Kind, r.ResourceId, r.HouseholdId, h.MemberNo, h.DisplayName, r.StartAt, r.EndAt }).ToListAsync(ct);
        var rIds = rows.Select(r => r.ResourceId).Distinct().ToList();
        var names = await db.ReservationResources.AsNoTracking().Where(x => rIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        return new UnenteredUsageWarningDto(count, rows.Select(r => new UnenteredReservationDto(r.Id, r.Kind, names.GetValueOrDefault(r.ResourceId) ?? "", r.HouseholdId, r.MemberNo, r.DisplayName, r.StartAt, r.EndAt)).ToList());
    }

    public static ApiException PeriodClosed() =>
        new(ApiErrorCodes.PeriodClosed, "Bu dönem kapalı (kilitli).", StatusCodes.Status409Conflict);

    public static ApiException PeriodNotFound() => new(ApiErrorCodes.NotFound, "Dönem bulunamadı.", StatusCodes.Status404NotFound);
}

// ---- Dönemler ----
/// <summary>Dönem listesi (yeniden eskiye) ve her dönemin hakediş durumu.</summary>
[RequirePermission(Perm.Ledger.View, Perm.Settlement.Prepare, Perm.Settlement.Approve)]
public sealed record ListPeriodsQuery : IQuery<IReadOnlyList<PeriodListItemDto>>;

internal sealed class ListPeriodsHandler(AppDbContext db, TimeProvider time) : IQueryHandler<ListPeriodsQuery, IReadOnlyList<PeriodListItemDto>>
{
    public async Task<IReadOnlyList<PeriodListItemDto>> Handle(ListPeriodsQuery q, CancellationToken ct)
    {
        var today = TurkeyTime.ToLocalDate(time.GetUtcNow());
        var periods = await db.SettlementPeriods.AsNoTracking().OrderByDescending(p => p.StartDate).Take(120).ToListAsync(ct);
        var ids = periods.Select(p => p.Id).ToList();
        var runs = await db.SettlementRuns.AsNoTracking().Where(r => ids.Contains(r.PeriodId)).Select(r => new { r.PeriodId, r.Status, r.Revision }).ToDictionaryAsync(r => r.PeriodId, ct);
        return periods.Select(p => new PeriodListItemDto(LedgerAccess.ToDto(p), p.EndDate < today, p.StartDate <= today && today <= p.EndDate,
            runs.TryGetValue(p.Id, out var r) ? r.Status : null, runs.TryGetValue(p.Id, out var r2) ? r2.Revision : null)).ToList();
    }
}

internal static class PeriodSettingsMapping
{
    public static async Task<PeriodSettingsDto> Build(AppDbContext db, IPeriodService periods, TimeProvider time, CancellationToken ct, int? previewStartDay = null)
    {
        var stored = await db.PeriodSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var startDay = await periods.GetStartDay(ct);
        var today = TurkeyTime.ToLocalDate(time.GetUtcNow());
        var current = await periods.FindForDate(today, ct);
        var last = await db.SettlementPeriods.AsNoTracking().OrderByDescending(p => p.EndDate).FirstOrDefaultAsync(ct);
        var calcDay = previewStartDay ?? startDay; // önizleme: kaydetmeden yalnızca sonraki dönem hesabı
        var (start, end) = last is null ? PeriodCalendar.Containing(today, calcDay) : PeriodCalendar.After(last.EndDate, calcDay);
        return new PeriodSettingsDto(startDay, stored is null, stored?.UpdatedAt, current is null ? null : LedgerAccess.ToDto(current), start, end, previewStartDay);
    }
}

[RequirePermission(Perm.Ledger.View, Perm.Settlement.Prepare, Perm.Settlement.Approve, Perm.Settlement.PeriodSettingsManage)]
public sealed record GetPeriodSettingsQuery(int? PreviewStartDay = null) : IQuery<PeriodSettingsDto>;

internal sealed class GetPeriodSettingsValidator : AbstractValidator<GetPeriodSettingsQuery>
{
    public GetPeriodSettingsValidator() =>
        RuleFor(x => x.PreviewStartDay).InclusiveBetween(PeriodCalendar.MinStartDay, PeriodCalendar.MaxStartDay)
            .When(x => x.PreviewStartDay is not null).WithMessage("Başlangıç günü 1 ile 28 arasında olmalı.");
}

internal sealed class GetPeriodSettingsHandler(AppDbContext db, IPeriodService periods, TimeProvider time) : IQueryHandler<GetPeriodSettingsQuery, PeriodSettingsDto>
{
    public Task<PeriodSettingsDto> Handle(GetPeriodSettingsQuery q, CancellationToken ct) => PeriodSettingsMapping.Build(db, periods, time, ct, q.PreviewStartDay);
}

/// <summary>
/// Dönem başlangıç gününü (1-28) belirler: kooperatif kuralı, yönetim kurulu. YALNIZCA henüz oluşmamış dönemleri etkiler;
/// açık ve kapalı dönemlerin sınırları değişmez (geçiş dönemi kısa/uzun olabilir).
/// </summary>
[RequirePermission(Perm.Settlement.PeriodSettingsManage)]
public sealed record SetPeriodStartDayCommand(int StartDay) : ICommand<PeriodSettingsDto>;

internal sealed class SetPeriodStartDayValidator : AbstractValidator<SetPeriodStartDayCommand>
{
    public SetPeriodStartDayValidator() =>
        RuleFor(x => x.StartDay).InclusiveBetween(PeriodCalendar.MinStartDay, PeriodCalendar.MaxStartDay).WithMessage("Başlangıç günü 1 ile 28 arasında olmalı.");
}

internal sealed class SetPeriodStartDayHandler(AppDbContext db, IPeriodService periods, ICurrentUser user, TimeProvider time)
    : ICommandHandler<SetPeriodStartDayCommand, PeriodSettingsDto>
{
    public async Task<PeriodSettingsDto> Handle(SetPeriodStartDayCommand c, CancellationToken ct)
    {
        var settings = await db.PeriodSettings.FirstOrDefaultAsync(ct);
        if (settings is null) db.PeriodSettings.Add(new PeriodSettings { StartDay = c.StartDay, UpdatedAt = time.GetUtcNow(), UpdatedByUserId = user.UserId });
        else { settings.StartDay = c.StartDay; settings.UpdatedAt = time.GetUtcNow(); settings.UpdatedByUserId = user.UserId; }
        await db.SaveChangesAsync(ct);
        return await PeriodSettingsMapping.Build(db, periods, time, ct);
    }
}

// ---- Hakediş: taslak hazırlama (muhasebe) ----
/// <summary>
/// Dönemin hakediş taslağını (önizleme) hazırlar ya da yeniden hesaplar (defterden; önceki taslağın satırları atılır, revizyon artar).
/// Yalnızca açık dönem için. Veri yazmaz (defter değişmez); yalnızca taslak satırlarını saklar.
/// </summary>
[RequirePermission(Perm.Settlement.Prepare)]
public sealed record PrepareSettlementCommand(Guid PeriodId) : ICommand<SettlementRunDto>;

internal sealed class PrepareSettlementHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<PrepareSettlementCommand, SettlementRunDto>
{
    public async Task<SettlementRunDto> Handle(PrepareSettlementCommand c, CancellationToken ct)
    {
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.KeyFor($"settlement|{c.PeriodId}"), ct);
        var period = await db.SettlementPeriods.FirstOrDefaultAsync(p => p.Id == c.PeriodId, ct) ?? throw SettlementMapping.PeriodNotFound();
        if (period.Status != PeriodStatus.Open) throw SettlementMapping.PeriodClosed();

        var calc = SettlementCalculator.Calculate(await LedgerAggregates.ForPeriod(db, period.Id, null, ct));
        var run = await db.SettlementRuns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.PeriodId == period.Id, ct);
        var now = time.GetUtcNow();
        if (run is null)
        {
            run = new SettlementRun { Id = Guid.CreateVersion7(), PeriodId = period.Id, Status = SettlementRunStatus.Draft, Revision = 0, PreparedAt = now };
            db.SettlementRuns.Add(run);
        }
        else
        {
            if (run.Status != SettlementRunStatus.Draft) throw SettlementMapping.PeriodClosed();
            db.SettlementLines.RemoveRange(run.Lines);
            run.Lines.Clear();
            await db.SaveChangesAsync(ct); // eski satırlar önce silinir (aynı hane için tekil kısıt)
        }

        run.Revision++;
        run.PreparedAt = now;
        run.PreparedByUserId = user.UserId;
        foreach (var s in calc)
        {
            // Açıkça Add: anahtarı dolu çocuk, izlenen ebeveynin koleksiyonuna eklenirse EF "var olan" (Modified) sanar.
            var line = new SettlementLine
            {
                Id = Guid.CreateVersion7(), RunId = run.Id, HouseholdId = s.HouseholdId, CarryIn = s.CarryIn, MilkEarnings = s.MilkEarnings,
                Deductions = s.Deductions, Payouts = s.Payouts, ClosingBalance = s.ClosingBalance,
            };
            db.SettlementLines.Add(line); // ilişki düzeltmesi satırı run.Lines'a kendisi ekler
        }
        await db.SaveChangesAsync(ct);
        return await SettlementMapping.RunDto(db, run, period, isStale: false, time.GetUtcNow(), ct);
    }
}

// ---- Hakediş: görüntüleme ----
/// <summary>Dönemin hakediş taslağı/sonucu ve hane satırları. Taslak yoksa 404.</summary>
[RequirePermission(Perm.Ledger.View, Perm.Settlement.Prepare, Perm.Settlement.Approve)]
public sealed record GetSettlementQuery(Guid PeriodId, string? Search, int Page = 1, int PageSize = 50) : IQuery<SettlementDetailDto>;

internal sealed class GetSettlementHandler(AppDbContext db, TimeProvider time) : IQueryHandler<GetSettlementQuery, SettlementDetailDto>
{
    public async Task<SettlementDetailDto> Handle(GetSettlementQuery q, CancellationToken ct)
    {
        var period = await db.SettlementPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == q.PeriodId, ct) ?? throw SettlementMapping.PeriodNotFound();
        var run = await db.SettlementRuns.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.PeriodId == period.Id, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Bu dönem için hakediş taslağı henüz hazırlanmadı.", StatusCodes.Status404NotFound);

        var stale = false;
        if (run.Status == SettlementRunStatus.Draft)
            stale = SettlementMapping.IsStale(run.Lines, SettlementCalculator.Calculate(await LedgerAggregates.ForPeriod(db, period.Id, null, ct)));
        var dto = await SettlementMapping.RunDto(db, run, period, stale, time.GetUtcNow(), ct);

        var ids = run.Lines.Select(l => l.HouseholdId).ToList();
        var households = db.Households.AsNoTracking().Where(h => ids.Contains(h.Id));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = Paging.LikePattern(q.Search);
            households = households.Where(h => EF.Functions.ILike(h.MemberNo, pattern) || EF.Functions.ILike(h.DisplayName, pattern));
        }
        var matched = await households.OrderBy(h => h.MemberNo).Select(h => new { h.Id, h.MemberNo, h.DisplayName }).ToListAsync(ct);
        var lineById = run.Lines.ToDictionary(l => l.HouseholdId);
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var items = matched.Skip((page - 1) * size).Take(size).Select(h =>
        {
            var l = lineById[h.Id];
            return new SettlementLineDto(h.Id, h.MemberNo, h.DisplayName, l.CarryIn, l.MilkEarnings, l.Deductions, l.Payouts, l.ClosingBalance);
        }).ToList();
        return new SettlementDetailDto(dto, new PagedResult<SettlementLineDto>(items, page, size, matched.Count));
    }
}

// ---- Hakediş: onay + dönem kilidi (yönetim kurulu) ----
/// <summary>
/// Yönetim kurulu, GÖRDÜĞÜ taslağı (<see cref="Revision"/>) onaylar: dönem kilitlenir, kapanış bakiyeleri (artı ve eksi) sonraki döneme devir kaydı olur.
/// Dönem bitmeden (Türkiye günü) kapatılamaz. Kilit alınır, defter yeniden hesaplanır; taslakla farklıysa onay reddedilir (409 stale_settlement_draft)
/// ve hiçbir şey değişmez: yönetim kurulu onayladığından farklı bir sonucu kilitlemez.
/// </summary>
[RequirePermission(Perm.Settlement.Approve)]
public sealed record ApproveSettlementCommand(Guid PeriodId, int Revision) : ICommand<SettlementRunDto>;

internal sealed class ApproveSettlementHandler(AppDbContext db, ILedger ledger, IPeriodService periods, ICurrentUser user, TimeProvider time, IAuditContext audit)
    : ICommandHandler<ApproveSettlementCommand, SettlementRunDto>
{
    public async Task<SettlementRunDto> Handle(ApproveSettlementCommand c, CancellationToken ct)
    {
        // Kilit sırası (AdvisoryLocks): settlement|dönem -> LedgerBulk -> PeriodCreation -> dönem satırı. Açılış bakiyesi aktarımı da
        // LedgerBulk -> PeriodCreation sırasını izler; böylece onay ile aktarım (yeni dönem henüz yokken bile) kilitlenmeden sırayla işlenir.
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.KeyFor($"settlement|{c.PeriodId}"), ct);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.LedgerBulk, ct);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.PeriodCreation, ct);
        var period = await db.SettlementPeriods.FirstOrDefaultAsync(p => p.Id == c.PeriodId, ct) ?? throw SettlementMapping.PeriodNotFound();
        if (period.Status != PeriodStatus.Open) throw SettlementMapping.PeriodClosed();

        var run = await db.SettlementRuns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.PeriodId == period.Id, ct)
            ?? throw new ApiException(ApiErrorCodes.Conflict, "Önce muhasebenin hakediş taslağını hazırlaması gerekir.", StatusCodes.Status409Conflict);
        if (run.Status != SettlementRunStatus.Draft) throw SettlementMapping.PeriodClosed();
        if (run.Revision != c.Revision)
            throw new ApiException(ApiErrorCodes.StaleSettlementDraft, "Taslak, gördüğünüzden sonra yeniden hazırlanmış; güncel taslağı inceleyip tekrar onaylayın.", StatusCodes.Status409Conflict);

        // Devir zinciri bozulmasın: önceki dönemler kapanmadan sonraki dönem kapatılamaz.
        if (await db.SettlementPeriods.AnyAsync(p => p.EndDate < period.StartDate && p.Status == PeriodStatus.Open, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Önce önceki dönem(ler) kapatılmalı; devir kayıtları sırayla ilerler.", StatusCodes.Status409Conflict);

        var now = time.GetUtcNow();
        if (TurkeyTime.ToLocalDate(now) <= period.EndDate)
            throw new ApiException(ApiErrorCodes.Conflict, "Dönem henüz bitmedi; dönem sonu geçmeden kapatılamaz.", StatusCodes.Status409Conflict);

        // Devir için sonraki dönem, dönem satırı kilitlenmeden ÖNCE hazırlanır (kilit sırası).
        var next = await periods.EnsureForDate(period.EndDate.AddDays(1), ct);

        // Kilit: dönem satırı güncellenir. Eşzamanlı bir kayıt ekleme (veritabanı tetikleyicisi dönem satırını paylaşımlı kilitler) bitene kadar
        // beklenir; bundan sonraki her ekleme "dönem kilitli" ile reddedilir. Hesap kilitten SONRA yapılır: hiçbir kayıt kaçmaz.
        period.Status = PeriodStatus.Closed;
        period.ClosedAt = now;
        period.ClosedByUserId = user.UserId;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw SettlementMapping.PeriodClosed();
        }

        var fresh = SettlementCalculator.Calculate(await LedgerAggregates.ForPeriod(db, period.Id, null, ct));
        if (SettlementMapping.IsStale(run.Lines, fresh))
            throw new ApiException(ApiErrorCodes.StaleSettlementDraft,
                "Taslak hazırlandıktan sonra defterde değişiklik oldu; taslağı yeniden hazırlayıp tekrar onaylayın. Dönem kapatılmadı.", StatusCodes.Status409Conflict);

        // Devir: artı da eksi de bakiye sonraki dönemin ilk kaydı olur (sıfır olanlar yazılmaz).
        var carryAt = TurkeyTime.StartOfDay(next.StartDate);
        var label = $"{period.StartDate:dd.MM.yyyy} - {period.EndDate:dd.MM.yyyy} dönemi devri";
        var requests = new List<LedgerAppendRequest>();
        foreach (var line in run.Lines.OrderBy(l => l.HouseholdId))
            if (SettlementCalculator.PlanCarryOver(SettlementMapping.ToCalc(line)) is { } plan)
                requests.Add(new LedgerAppendRequest(plan.HouseholdId, plan.Direction, LedgerCategory.CarryOver, plan.Amount,
                    LedgerSources.Settlement, line.Id, 0, null, null, null, label, carryAt));
        if (requests.Count > 0) await ledger.AppendMany(requests, ct);

        run.Status = SettlementRunStatus.Approved;
        run.ApprovedAt = now;
        run.ApprovedByUserId = user.UserId;
        await db.SaveChangesAsync(ct);

        audit.Details = new AuditDetails { Summary = $"{label.Replace(" devri", "")} kapatıldı; {requests.Count} devir kaydı yazıldı." };
        return await SettlementMapping.RunDto(db, run, period, isStale: false, time.GetUtcNow(), ct);
    }
}
