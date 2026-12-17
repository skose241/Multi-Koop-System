using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Reservations.Domain;

namespace MultiKoop.Api.Modules.Reservations.Features;

/// <summary>Çiftçiye dönen dolu aralık: hane, kişi, durum ya da kimlik YOKTUR; yalnızca kendi hanesinin kaydı işaretlenir.</summary>
public sealed record BusyRangeDto(DateTimeOffset StartAt, DateTimeOffset EndAt, bool IsMine);

public sealed record AvailabilityDto(ReservationResourceDto Resource, DateTimeOffset From, DateTimeOffset To, IReadOnlyList<BusyRangeDto> BusyRanges);

public sealed record MachineOperatorDto(Guid UserId, string FullName, bool IsBusy);

internal static class ReservationQueryRules
{
    public const int MaxWindowDays = 62;

    /// <summary>Tarih süzgeci makul aralıkta olmalı (uç tarihlerde sınır taşması 500 değil 400 döner).</summary>
    public static void EnsureDate(DateOnly date, string name)
    {
        if (date.Year is < 2000 or > 2200) throw new ApiException(ApiErrorCodes.BadRequest, $"{name} tarihi 2000 ile 2200 yılları arasında olmalı.");
    }

    public static void EnsureWindow(DateTimeOffset from, DateTimeOffset to)
    {
        if (from.Year is < 2000 or > 2200 || to.Year is < 2000 or > 2200) throw new ApiException(ApiErrorCodes.BadRequest, "Tarihler 2000 ile 2200 yılları arasında olmalı.");
        if (to <= from) throw new ApiException(ApiErrorCodes.BadRequest, "Bitiş, başlangıçtan sonra olmalı.");
        if (to - from > TimeSpan.FromDays(MaxWindowDays)) throw new ApiException(ApiErrorCodes.BadRequest, $"Tarih aralığı en fazla {MaxWindowDays} gün olabilir.");
    }
}

// ---- Müsaitlik (çiftçi + personel; kimlik yok) ----
/// <summary>
/// Bir kaynağın dolu aralıkları (en çok 62 günlük pencere). Yalnızca "Dolu": hane, kişi, durum ve kimlik dönmez (Beklemede ve Onaylı saati tutar; süresi geçmiş bekleyen talep dolu sayılmaz).
/// Çağıranın kendi hanesine ait aralıklar <c>isMine</c> ile işaretlenir. Personelin hane bilgili takvimi için <c>calendar</c> ucu kullanılır.
/// </summary>
[RequirePermission(Perm.Water.RequestOwn, Perm.Water.Request, Perm.Water.Approve, Perm.Machine.RequestOwn, Perm.Machine.Request, Perm.Machine.Approve)]
public sealed record GetAvailabilityQuery(Guid ResourceId, DateTimeOffset From, DateTimeOffset To) : IQuery<AvailabilityDto>;

internal sealed class GetAvailabilityHandler(AppDbContext db, ICurrentUser user, IOptions<ReservationOptions> options, TimeProvider time) : IQueryHandler<GetAvailabilityQuery, AvailabilityDto>
{
    public async Task<AvailabilityDto> Handle(GetAvailabilityQuery q, CancellationToken ct)
    {
        ReservationQueryRules.EnsureWindow(q.From, q.To);
        var resource = await db.ReservationResources.AsNoTracking().FirstOrDefaultAsync(r => r.Id == q.ResourceId, ct) ?? throw ReservationAccess.ResourceNotFound();
        if (!user.HasAnyPermission(ReservationAccess.OwnPerm(resource.Kind), ReservationAccess.RequestPerm(resource.Kind), ReservationAccess.ApprovePerm(resource.Kind)))
            throw ReservationAccess.Forbidden("Bu tür için rezervasyon izniniz yok.");
        var now = time.GetUtcNow();
        var mine = user.HouseholdId;
        var rows = await db.Reservations.AsNoTracking().Where(r => r.ResourceId == resource.Id && r.StartAt < q.To && q.From < r.EndAt
                && (r.Status == ReservationStatus.Approved || (r.Status == ReservationStatus.Pending && r.StartAt > now)))
            .OrderBy(r => r.StartAt).ThenBy(r => r.Id).Select(r => new BusyRangeDto(r.StartAt, r.EndAt, mine != null && r.HouseholdId == mine)).ToListAsync(ct);
        var dto = (await ReservationDefinitions.ToDtos(db, [resource], await ReservationAccess.LoadSettings(db, options, ct), now, ReservationAccess.IsPersonnel(user), ct))[0];
        return new AvailabilityDto(dto, q.From, q.To, rows);
    }
}

// ---- Personel takvimi (hane bilgili) ----
/// <summary>
/// Personel takvimi (hane bilgisiyle): verilen pencerede (en çok 62 gün) kuyu/makine rezervasyonları. Varsayılan olarak Beklemede/Onaylı/Tamamlandı; <c>includeClosed</c> ile
/// reddedilen, iptal, süresi düşen ve kullanılmadı da gelir. Kullanıcı yalnızca personel olduğu türleri görür.
/// </summary>
[RequirePermission(Perm.Water.Request, Perm.Water.Approve, Perm.Machine.Request, Perm.Machine.Approve, Perm.Reservations.RulesManage)]
public sealed record GetReservationCalendarQuery(ResourceKind? Kind, Guid? ResourceId, DateTimeOffset From, DateTimeOffset To, bool IncludeClosed = false) : IQuery<IReadOnlyList<ReservationDto>>;

internal sealed class GetReservationCalendarHandler(AppDbContext db, ICurrentUser user, IOptions<ReservationOptions> options, TimeProvider time) : IQueryHandler<GetReservationCalendarQuery, IReadOnlyList<ReservationDto>>
{
    public const int MaxRows = 500;

    public async Task<IReadOnlyList<ReservationDto>> Handle(GetReservationCalendarQuery q, CancellationToken ct)
    {
        ReservationQueryRules.EnsureWindow(q.From, q.To);
        var kinds = ReservationAccess.StaffKinds(user).Where(k => q.Kind is null || q.Kind == k).ToList();
        var now = time.GetUtcNow();
        var query = db.Reservations.AsNoTracking().Where(r => kinds.Contains(r.Kind) && r.StartAt < q.To && q.From < r.EndAt);
        if (q.ResourceId is { } rid) query = query.Where(r => r.ResourceId == rid);
        if (!q.IncludeClosed) query = query.Where(r => r.Status == ReservationStatus.Approved || r.Status == ReservationStatus.Completed || (r.Status == ReservationStatus.Pending && r.StartAt > now));
        var rows = await query.OrderBy(r => r.StartAt).ThenBy(r => r.Id).Take(MaxRows + 1).ToListAsync(ct);
        // Sessizce kesmek yanlış "boş" izlenimi verir: sınır aşılırsa aralığı daraltması istenir.
        if (rows.Count > MaxRows) throw new ApiException(ApiErrorCodes.BadRequest, $"Bu aralıkta {MaxRows} kayıttan fazla rezervasyon var; tarih aralığını (ya da kaynağı) daraltın.");
        return await ReservationAccess.ToDtos(db, user, rows, await ReservationAccess.LoadSettings(db, options, ct), now, ct);
    }
}

// ---- Liste (personel) ----
/// <summary>
/// Personel listesi: durum, tür, kaynak, hane, tarih (başlangıç günü, Türkiye), "sınır aşıldı" ve "kendi talebini onayladı" süzgeçleriyle; en yeni başlangıç önce. Kullanıcı yalnızca personel olduğu türleri görür.
/// <c>UsageDueOnly</c>: kullanım saati girilecek işler (onaylı ve başlamış); unutulan eski işler üstte olsun diye EN ESKİ önce sıralanır.
/// </summary>
[RequirePermission(Perm.Water.Request, Perm.Water.Approve, Perm.Machine.Request, Perm.Machine.Approve, Perm.Reservations.RulesManage)]
public sealed record ListReservationsQuery(
    ReservationStatus? Status, ResourceKind? Kind, Guid? ResourceId, Guid? HouseholdId, DateOnly? From, DateOnly? To, bool? ExceededOnly, bool? SelfApprovedOnly, bool? PendingOnly, bool? UsageDueOnly,
    int Page = 1, int PageSize = 50) : IQuery<PagedResult<ReservationDto>>;

internal sealed class ListReservationsHandler(AppDbContext db, ICurrentUser user, IOptions<ReservationOptions> options, TimeProvider time) : IQueryHandler<ListReservationsQuery, PagedResult<ReservationDto>>
{
    public async Task<PagedResult<ReservationDto>> Handle(ListReservationsQuery q, CancellationToken ct)
    {
        var kinds = ReservationAccess.StaffKinds(user).Where(k => q.Kind is null || q.Kind == k).ToList();
        var now = time.GetUtcNow();
        var query = db.Reservations.AsNoTracking().Where(r => kinds.Contains(r.Kind));
        if (q.Status is { } s) query = query.Where(r => r.Status == s);
        if (q.PendingOnly == true) query = query.Where(r => r.Status == ReservationStatus.Pending && r.StartAt > now); // onay bekleyenler (süresi geçenler hariç)
        if (q.UsageDueOnly == true) query = query.Where(r => r.Status == ReservationStatus.Approved && r.StartAt <= now);
        if (q.ResourceId is { } rid) query = query.Where(r => r.ResourceId == rid);
        if (q.HouseholdId is { } hid) query = query.Where(r => r.HouseholdId == hid);
        if (q.From is { } fromDate) ReservationQueryRules.EnsureDate(fromDate, "Başlangıç");
        if (q.To is { } toDate) ReservationQueryRules.EnsureDate(toDate, "Bitiş");
        if (q.From is { } from) { var f = TurkeyTime.StartOfDay(from); query = query.Where(r => r.StartAt >= f); }
        if (q.To is { } to) { var t = TurkeyTime.StartOfDay(to.AddDays(1)); query = query.Where(r => r.StartAt < t); }
        if (q.ExceededOnly == true) query = query.Where(r => r.ExceededLimit);
        if (q.SelfApprovedOnly == true) query = query.Where(r => r.SelfApproved);
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var ordered = q.UsageDueOnly == true ? query.OrderBy(r => r.StartAt).ThenBy(r => r.Id) : query.OrderByDescending(r => r.StartAt).ThenByDescending(r => r.Id);
        var rows = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<ReservationDto>(await ReservationAccess.ToDtos(db, user, rows, await ReservationAccess.LoadSettings(db, options, ct), now, ct), page, size, total);
    }
}

// ---- Çiftçinin kendi listesi ----
/// <summary>Çiftçinin kendi hanesinin rezervasyonları (su + makine; yalnızca .Own izni olduğu türler); yaklaşanlar için <c>upcomingOnly</c>. En yeni başlangıç önce.</summary>
[RequirePermission(Perm.Water.RequestOwn, Perm.Machine.RequestOwn)]
public sealed record ListMyReservationsQuery(ResourceKind? Kind, ReservationStatus? Status, bool? UpcomingOnly, int Page = 1, int PageSize = 50) : IQuery<PagedResult<ReservationDto>>;

internal sealed class ListMyReservationsHandler(AppDbContext db, ICurrentUser user, IOptions<ReservationOptions> options, TimeProvider time) : IQueryHandler<ListMyReservationsQuery, PagedResult<ReservationDto>>
{
    public async Task<PagedResult<ReservationDto>> Handle(ListMyReservationsQuery q, CancellationToken ct)
    {
        var household = user.HouseholdId ?? throw ReservationAccess.Forbidden("Hane sorumlusu olmayan kullanıcının kendi hanesi yoktur.");
        var kinds = new[] { ResourceKind.Well, ResourceKind.Machine }.Where(k => ReservationAccess.HasOwn(user, k) && (q.Kind is null || q.Kind == k)).ToList();
        var now = time.GetUtcNow();
        var query = db.Reservations.AsNoTracking().Where(r => r.HouseholdId == household && kinds.Contains(r.Kind));
        if (q.Status is { } s) query = query.Where(r => r.Status == s);
        if (q.UpcomingOnly == true) query = query.Where(r => r.EndAt > now && (r.Status == ReservationStatus.Approved || (r.Status == ReservationStatus.Pending && r.StartAt > now)));
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(r => r.StartAt).ThenByDescending(r => r.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<ReservationDto>(await ReservationAccess.ToDtos(db, user, rows, await ReservationAccess.LoadSettings(db, options, ct), now, ct), page, size, total);
    }
}

// ---- Ayrıntı ----
/// <summary>Rezervasyon ayrıntısı: personel her rezervasyonu, çiftçi yalnızca kendi hanesininkini görür (başkasınınki 404). Personele kullanım düzeltme geçmişi de döner.</summary>
[RequirePermission(Perm.Water.RequestOwn, Perm.Water.Request, Perm.Water.Approve, Perm.Machine.RequestOwn, Perm.Machine.Request, Perm.Machine.Approve, Perm.Reservations.RulesManage)]
public sealed record GetReservationQuery(Guid ReservationId) : IQuery<ReservationDetailDto>;

internal sealed class GetReservationHandler(AppDbContext db, ICurrentUser user, IOptions<ReservationOptions> options, TimeProvider time) : IQueryHandler<GetReservationQuery, ReservationDetailDto>
{
    public async Task<ReservationDetailDto> Handle(GetReservationQuery q, CancellationToken ct)
    {
        var r = await db.Reservations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.ReservationId, ct) ?? throw ReservationAccess.NotFound();
        ReservationAccess.EnsureCanView(user, r.Kind, r.HouseholdId);
        var dto = (await ReservationAccess.ToDtos(db, user, [r], await ReservationAccess.LoadSettings(db, options, ct), time.GetUtcNow(), ct))[0];
        IReadOnlyList<ReservationCorrectionDto>? corrections = null;
        if (ReservationAccess.IsStaff(user, r.Kind))
        {
            var rows = await db.ReservationCorrections.AsNoTracking().Where(c => c.ReservationId == r.Id).OrderBy(c => c.Revision).ToListAsync(ct);
            var uIds = rows.Select(c => c.CorrectedByUserId).Distinct().ToList();
            var names = await db.Users.AsNoTracking().Where(u => uIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
            corrections = rows.Select(c => new ReservationCorrectionDto(c.Revision, c.OldStatus, c.NewStatus, c.OldActualStartAt, c.OldActualHours, c.OldChargeAmount,
                c.NewActualStartAt, c.NewActualHours, c.NewChargeAmount, c.Reason, names.GetValueOrDefault(c.CorrectedByUserId), c.CorrectedAt)).ToList();
        }
        return new ReservationDetailDto(dto, corrections);
    }
}

// ---- Operatör seçim listesi ----
/// <summary>
/// Makine işi için operatör adayları: makine onay izni olan aktif kullanıcılar. Saat aralığı verilirse o aralıkta başka onaylı işi olanlar <c>isBusy</c> işaretlenir.
/// </summary>
[RequirePermission(Perm.Machine.Approve)]
public sealed record ListMachineOperatorsQuery(DateTimeOffset? StartAt, DateTimeOffset? EndAt, Guid? ExceptReservationId) : IQuery<IReadOnlyList<MachineOperatorDto>>;

internal sealed class ListMachineOperatorsHandler(AppDbContext db) : IQueryHandler<ListMachineOperatorsQuery, IReadOnlyList<MachineOperatorDto>>
{
    public async Task<IReadOnlyList<MachineOperatorDto>> Handle(ListMachineOperatorsQuery q, CancellationToken ct)
    {
        var users = await ReservationAccess.OperatorQuery(db).Select(u => new { u.Id, u.Person.FullName }).OrderBy(u => u.FullName).ThenBy(u => u.Id).ToListAsync(ct);
        var busy = new HashSet<Guid>();
        if (q.StartAt is { } s && q.EndAt is { } e && e > s)
        {
            var ids = users.Select(u => u.Id).ToList();
            busy = (await db.Reservations.AsNoTracking().Where(r => r.Status == ReservationStatus.Approved && r.OperatorUserId != null && ids.Contains(r.OperatorUserId.Value)
                    && r.Id != q.ExceptReservationId && r.StartAt < e && s < r.EndAt).Select(r => r.OperatorUserId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
        }
        return users.Select(u => new MachineOperatorDto(u.Id, u.FullName, busy.Contains(u.Id))).ToList();
    }
}
