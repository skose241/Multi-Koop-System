using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Milk.Domain;

namespace MultiKoop.Api.Modules.Milk.Features;

public sealed record RouteCollectorDto(Guid UserId, string FullName);
public sealed record RouteSummaryDto(Guid Id, string Name, bool IsActive, int HouseholdCount, IReadOnlyList<RouteCollectorDto> Collectors);
/// <summary>Güzergahtaki hane: yalnızca üye no, ad ve sıra (TC/telefon yok).</summary>
public sealed record RouteHouseholdDto(Guid HouseholdId, string MemberNo, string DisplayName, int SortOrder, HouseholdStatus Status);
public sealed record RouteDetailDto(RouteSummaryDto Route, IReadOnlyList<RouteHouseholdDto> Households);
public sealed record RouteIdResult(Guid Id);

internal static class RouteQueries
{
    public static ApiException NotFound() => new(ApiErrorCodes.NotFound, "Güzergah bulunamadı.", StatusCodes.Status404NotFound);

    public static async Task<List<RouteSummaryDto>> Summaries(AppDbContext db, IQueryable<MilkRoute> routes, CancellationToken ct)
    {
        var list = await routes.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct);
        var ids = list.Select(r => r.Id).ToList();
        var counts = await db.MilkRouteHouseholds.AsNoTracking().Where(h => ids.Contains(h.RouteId)).GroupBy(h => h.RouteId)
            .Select(g => new { RouteId = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.RouteId, x => x.Count, ct);
        var collectors = await db.MilkRouteCollectors.AsNoTracking().Where(c => ids.Contains(c.RouteId))
            .Join(db.Users, c => c.UserId, u => u.Id, (c, u) => new { c.RouteId, c.UserId, u.Person.FullName }).ToListAsync(ct);
        return list.Select(r => new RouteSummaryDto(r.Id, r.Name, r.IsActive, counts.GetValueOrDefault(r.Id),
            collectors.Where(c => c.RouteId == r.Id).OrderBy(c => c.FullName).Select(c => new RouteCollectorDto(c.UserId, c.FullName)).ToList())).ToList();
    }
}

/// <summary>Güzergah seçenekleri: yalnızca kimlik, ad, aktiflik (günlük liste süzgeci için). Hane ve toplayıcı bilgisi YOKTUR.</summary>
public sealed record MilkRouteOptionDto(Guid Id, string Name, bool IsActive);

[RequirePermission(Perm.Milk.View, Perm.Milk.RoutesManage)]
public sealed record ListMilkRouteOptionsQuery : IQuery<IReadOnlyList<MilkRouteOptionDto>>;

internal sealed class ListMilkRouteOptionsHandler(AppDbContext db) : IQueryHandler<ListMilkRouteOptionsQuery, IReadOnlyList<MilkRouteOptionDto>>
{
    public async Task<IReadOnlyList<MilkRouteOptionDto>> Handle(ListMilkRouteOptionsQuery q, CancellationToken ct) =>
        await db.MilkRoutes.AsNoTracking().OrderBy(r => r.Name).Select(r => new MilkRouteOptionDto(r.Id, r.Name, r.IsActive)).ToListAsync(ct);
}

/// <summary>Güzergah listesi (muhasebe).</summary>
[RequirePermission(Perm.Milk.RoutesManage)]
public sealed record ListMilkRoutesQuery : IQuery<IReadOnlyList<RouteSummaryDto>>;

internal sealed class ListMilkRoutesHandler(AppDbContext db) : IQueryHandler<ListMilkRoutesQuery, IReadOnlyList<RouteSummaryDto>>
{
    public async Task<IReadOnlyList<RouteSummaryDto>> Handle(ListMilkRoutesQuery q, CancellationToken ct) => await RouteQueries.Summaries(db, db.MilkRoutes, ct);
}

/// <summary>Güzergah ayrıntısı: sıralı haneler + atanmış toplayıcılar.</summary>
[RequirePermission(Perm.Milk.RoutesManage)]
public sealed record GetMilkRouteQuery(Guid Id) : IQuery<RouteDetailDto>;

internal sealed class GetMilkRouteHandler(AppDbContext db) : IQueryHandler<GetMilkRouteQuery, RouteDetailDto>
{
    public async Task<RouteDetailDto> Handle(GetMilkRouteQuery q, CancellationToken ct)
    {
        var summary = (await RouteQueries.Summaries(db, db.MilkRoutes.Where(r => r.Id == q.Id), ct)).FirstOrDefault() ?? throw RouteQueries.NotFound();
        var households = await db.MilkRouteHouseholds.AsNoTracking().Where(rh => rh.RouteId == q.Id).OrderBy(rh => rh.SortOrder)
            .Join(db.Households, rh => rh.HouseholdId, h => h.Id, (rh, h) => new RouteHouseholdDto(h.Id, h.MemberNo, h.DisplayName, rh.SortOrder, h.Status)).ToListAsync(ct);
        return new RouteDetailDto(summary, households);
    }
}

/// <summary>Güzergah oluşturur (muhasebe). Ad tekildir (büyük/küçük harf duyarsız).</summary>
[RequirePermission(Perm.Milk.RoutesManage)]
public sealed record CreateMilkRouteCommand(string Name) : ICommand<RouteIdResult>;

internal sealed class RouteNameRules
{
    public static string Normalize(string name) => name.Trim();
}

internal sealed class CreateMilkRouteValidator : AbstractValidator<CreateMilkRouteCommand>
{
    public CreateMilkRouteValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
}

internal sealed class CreateMilkRouteHandler(AppDbContext db, TimeProvider time) : ICommandHandler<CreateMilkRouteCommand, RouteIdResult>
{
    public async Task<RouteIdResult> Handle(CreateMilkRouteCommand c, CancellationToken ct)
    {
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.MilkRoutes, ct);
        var name = RouteNameRules.Normalize(c.Name);
        if (await db.MilkRoutes.AnyAsync(r => r.Name.ToLower() == name.ToLower(), ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Aynı adlı bir güzergah zaten var.", StatusCodes.Status409Conflict);
        var route = new MilkRoute { Id = Guid.CreateVersion7(), Name = name, IsActive = true, CreatedAt = time.GetUtcNow() };
        db.MilkRoutes.Add(route);
        await db.SaveChangesAsync(ct);
        return new RouteIdResult(route.Id);
    }
}

/// <summary>Güzergah adını değiştirir / pasifleştirir-aktifleştirir (pasif güzergah toplayıcı listesinde görünmez; atamalar korunur).</summary>
[RequirePermission(Perm.Milk.RoutesManage)]
public sealed record UpdateMilkRouteCommand(Guid Id, string Name, bool IsActive) : ICommand<RouteIdResult>;

internal sealed class UpdateMilkRouteValidator : AbstractValidator<UpdateMilkRouteCommand>
{
    public UpdateMilkRouteValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
}

internal sealed class UpdateMilkRouteHandler(AppDbContext db) : ICommandHandler<UpdateMilkRouteCommand, RouteIdResult>
{
    public async Task<RouteIdResult> Handle(UpdateMilkRouteCommand c, CancellationToken ct)
    {
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.MilkRoutes, ct);
        var route = await db.MilkRoutes.FirstOrDefaultAsync(r => r.Id == c.Id, ct) ?? throw RouteQueries.NotFound();
        var name = RouteNameRules.Normalize(c.Name);
        if (await db.MilkRoutes.AnyAsync(r => r.Id != c.Id && r.Name.ToLower() == name.ToLower(), ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Aynı adlı bir güzergah zaten var.", StatusCodes.Status409Conflict);
        route.Name = name;
        route.IsActive = c.IsActive;
        await db.SaveChangesAsync(ct);
        return new RouteIdResult(route.Id);
    }
}

/// <summary>
/// Güzergahın hane listesini SIRALI olarak yazar (verilen liste tamamdır: listede olmayan haneler güzergahtan çıkar; sıra = liste sırası, 1'den).
/// Bir hane en çok bir güzergahtadır: başka güzergahtaki hane <c>MoveFromOtherRoutes</c> açık değilse 409 (hane no'larıyla) verir; açıksa taşınır.
/// Yalnızca aktif haneler eklenebilir.
/// </summary>
[RequirePermission(Perm.Milk.RoutesManage)]
public sealed record SetMilkRouteHouseholdsCommand(Guid RouteId, IReadOnlyList<Guid> HouseholdIds, bool MoveFromOtherRoutes) : ICommand<RouteDetailDto>;

internal sealed class SetMilkRouteHouseholdsValidator : AbstractValidator<SetMilkRouteHouseholdsCommand>
{
    public const int MaxHouseholds = 1000;
    public SetMilkRouteHouseholdsValidator()
    {
        RuleFor(x => x.HouseholdIds).NotNull().Must(l => l is null || l.Count <= MaxHouseholds).WithMessage($"Bir güzergahta en fazla {MaxHouseholds} hane olabilir.")
            .Must(l => l is null || l.Distinct().Count() == l.Count).WithMessage("Aynı hane listede birden fazla kez geçiyor.")
            .Must(l => l is null || l.All(i => i != Guid.Empty)).WithMessage("Geçersiz hane kimliği.");
    }
}

internal sealed class SetMilkRouteHouseholdsHandler(AppDbContext db) : ICommandHandler<SetMilkRouteHouseholdsCommand, RouteDetailDto>
{
    public async Task<RouteDetailDto> Handle(SetMilkRouteHouseholdsCommand c, CancellationToken ct)
    {
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.MilkRoutes, ct);
        if (!await db.MilkRoutes.AnyAsync(r => r.Id == c.RouteId, ct)) throw RouteQueries.NotFound();

        var ids = c.HouseholdIds.ToList();
        var households = await db.Households.AsNoTracking().Where(h => ids.Contains(h.Id)).Select(h => new { h.Id, h.MemberNo, h.Status }).ToDictionaryAsync(h => h.Id, ct);
        if (households.Count != ids.Count)
            throw new ApiException(ApiErrorCodes.NotFound, "Listedeki hanelerden bazıları bulunamadı.", StatusCodes.Status404NotFound);

        var current = await db.MilkRouteHouseholds.Where(rh => rh.RouteId == c.RouteId).ToListAsync(ct);
        var currentIds = current.Select(rh => rh.HouseholdId).ToHashSet();
        var inactiveNew = ids.Where(i => !currentIds.Contains(i) && households[i].Status != HouseholdStatus.Active).Select(i => households[i].MemberNo).ToList();
        if (inactiveNew.Count > 0)
            throw new ApiException(ApiErrorCodes.Conflict, $"Pasif haneler güzergaha eklenemez: {string.Join(", ", inactiveNew.Take(10))}.", StatusCodes.Status409Conflict);

        var others = await db.MilkRouteHouseholds.Where(rh => rh.RouteId != c.RouteId && ids.Contains(rh.HouseholdId)).ToListAsync(ct);
        if (others.Count > 0 && !c.MoveFromOtherRoutes)
            throw new ApiException(ApiErrorCodes.Conflict,
                $"Bazı haneler başka bir güzergahta (bir hane yalnızca bir güzergahta olabilir): {string.Join(", ", others.Select(o => households[o.HouseholdId].MemberNo).Take(10))}. Taşımak için onaylayın.",
                StatusCodes.Status409Conflict);

        // Başka güzergahtakiler bu güzergaha taşınır (anahtar hane olduğundan satır güncellenir).
        foreach (var o in others) o.RouteId = c.RouteId;
        db.MilkRouteHouseholds.RemoveRange(current.Where(rh => !ids.Contains(rh.HouseholdId)));
        var existing = current.Where(rh => ids.Contains(rh.HouseholdId)).ToDictionary(rh => rh.HouseholdId);
        var moved = others.ToDictionary(o => o.HouseholdId);
        for (var n = 0; n < ids.Count; n++)
        {
            var id = ids[n];
            if (existing.TryGetValue(id, out var row)) row.SortOrder = n + 1;
            else if (moved.TryGetValue(id, out var m)) m.SortOrder = n + 1;
            else db.MilkRouteHouseholds.Add(new MilkRouteHousehold { RouteId = c.RouteId, HouseholdId = id, SortOrder = n + 1 });
        }
        await db.SaveChangesAsync(ct);

        return await new GetMilkRouteHandler(db).Handle(new GetMilkRouteQuery(c.RouteId), ct);
    }
}

/// <summary>Güzergaha toplayıcı atar (verilen liste tamamdır). Toplayıcı, süt kaydı girme izni olan aktif bir kullanıcı olmalıdır. Bir toplayıcının birden çok güzergahı olabilir.</summary>
[RequirePermission(Perm.Milk.RoutesManage)]
public sealed record SetMilkRouteCollectorsCommand(Guid RouteId, IReadOnlyList<Guid> UserIds) : ICommand<RouteDetailDto>;

internal sealed class SetMilkRouteCollectorsValidator : AbstractValidator<SetMilkRouteCollectorsCommand>
{
    public SetMilkRouteCollectorsValidator() =>
        RuleFor(x => x.UserIds).NotNull().Must(l => l is null || l.Count <= 50).WithMessage("En fazla 50 toplayıcı atanabilir.")
            .Must(l => l is null || l.Distinct().Count() == l.Count).WithMessage("Aynı toplayıcı birden fazla kez geçiyor.");
}

internal static class CollectorQueries
{
    /// <summary>Süt kaydı girme iznine rol üzerinden sahip aktif kullanıcılar.</summary>
    public static IQueryable<User> Eligible(AppDbContext db) =>
        db.Users.AsNoTracking().Where(u => u.Status != UserStatus.Inactive
            && u.Roles.Any(ur => db.RolePermissions.Any(rp => rp.RoleId == ur.RoleId && rp.PermissionCode == Perm.Milk.Create)));
}

internal sealed class SetMilkRouteCollectorsHandler(AppDbContext db) : ICommandHandler<SetMilkRouteCollectorsCommand, RouteDetailDto>
{
    public async Task<RouteDetailDto> Handle(SetMilkRouteCollectorsCommand c, CancellationToken ct)
    {
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.MilkRoutes, ct);
        if (!await db.MilkRoutes.AnyAsync(r => r.Id == c.RouteId, ct)) throw RouteQueries.NotFound();
        var ids = c.UserIds.ToList();
        var eligible = await CollectorQueries.Eligible(db).Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct);
        if (eligible.Count != ids.Count)
            throw new ApiException(ApiErrorCodes.Conflict, "Atanan kullanıcılardan bazıları süt toplayıcı değil (süt kaydı girme izni yok) ya da pasif.", StatusCodes.Status409Conflict);

        var current = await db.MilkRouteCollectors.Where(rc => rc.RouteId == c.RouteId).ToListAsync(ct);
        db.MilkRouteCollectors.RemoveRange(current.Where(rc => !ids.Contains(rc.UserId)));
        foreach (var id in ids.Where(i => current.All(rc => rc.UserId != i)))
            db.MilkRouteCollectors.Add(new MilkRouteCollector { RouteId = c.RouteId, UserId = id });
        await db.SaveChangesAsync(ct);
        return await new GetMilkRouteHandler(db).Handle(new GetMilkRouteQuery(c.RouteId), ct);
    }
}

/// <summary>Toplayıcı olarak atanabilecek kullanıcılar (ad ve kimlik; TC/telefon yok).</summary>
[RequirePermission(Perm.Milk.RoutesManage)]
public sealed record ListMilkCollectorsQuery : IQuery<IReadOnlyList<RouteCollectorDto>>;

internal sealed class ListMilkCollectorsHandler(AppDbContext db) : IQueryHandler<ListMilkCollectorsQuery, IReadOnlyList<RouteCollectorDto>>
{
    public async Task<IReadOnlyList<RouteCollectorDto>> Handle(ListMilkCollectorsQuery q, CancellationToken ct) =>
        await CollectorQueries.Eligible(db).OrderBy(u => u.Person.FullName).Select(u => new RouteCollectorDto(u.Id, u.Person.FullName)).ToListAsync(ct);
}

// ---- Atama durumu (hane -> güzergah) ----
public sealed record HouseholdRouteAssignmentDto(Guid HouseholdId, string MemberNo, string DisplayName, Guid? RouteId, string? RouteName, int? SortOrder);

/// <summary>Aktif hanelerin güzergah atama durumu (atamasızları bulmak için). Arama: üye no veya ad.</summary>
[RequirePermission(Perm.Milk.RoutesManage)]
public sealed record ListRouteAssignmentsQuery(string? Search, bool? UnassignedOnly, int Page = 1, int PageSize = 50) : IQuery<PagedResult<HouseholdRouteAssignmentDto>>;

internal sealed class ListRouteAssignmentsHandler(AppDbContext db) : IQueryHandler<ListRouteAssignmentsQuery, PagedResult<HouseholdRouteAssignmentDto>>
{
    public async Task<PagedResult<HouseholdRouteAssignmentDto>> Handle(ListRouteAssignmentsQuery q, CancellationToken ct)
    {
        var query = db.Households.AsNoTracking().Where(h => h.Status == HouseholdStatus.Active);
        if (q.UnassignedOnly == true) query = query.Where(h => !db.MilkRouteHouseholds.Any(rh => rh.HouseholdId == h.Id));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = Paging.LikePattern(q.Search);
            query = query.Where(h => EF.Functions.ILike(h.MemberNo, pattern) || EF.Functions.ILike(h.DisplayName, pattern));
        }
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(h => h.MemberNo).Skip((page - 1) * size).Take(size).Select(h => new { h.Id, h.MemberNo, h.DisplayName }).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var assigned = await db.MilkRouteHouseholds.AsNoTracking().Where(rh => ids.Contains(rh.HouseholdId))
            .Join(db.MilkRoutes, rh => rh.RouteId, r => r.Id, (rh, r) => new { rh.HouseholdId, RouteId = r.Id, r.Name, rh.SortOrder }).ToDictionaryAsync(x => x.HouseholdId, ct);
        var items = rows.Select(r => new HouseholdRouteAssignmentDto(r.Id, r.MemberNo, r.DisplayName,
            assigned.GetValueOrDefault(r.Id)?.RouteId, assigned.GetValueOrDefault(r.Id)?.Name, assigned.GetValueOrDefault(r.Id)?.SortOrder)).ToList();
        return new PagedResult<HouseholdRouteAssignmentDto>(items, page, size, total);
    }
}

// ---- Toplayıcının "bugünkü listem" ----
public sealed record MySessionStatusDto(bool Recorded, Guid? RecordId, decimal? Kg);
public sealed record MyRouteHouseholdDto(Guid HouseholdId, string MemberNo, string DisplayName, int SortOrder, MySessionStatusDto Morning, MySessionStatusDto Evening);
public sealed record MyRouteDto(Guid RouteId, string Name, IReadOnlyList<MyRouteHouseholdDto> Households);
public sealed record MyRouteListDto(DateOnly Date, IReadOnlyList<MyRouteDto> Routes);

/// <summary>
/// Toplayıcının güzergahları: haneler sıralı; her hane için seçilen günde (boşsa bugün) sabah/akşam kaydı var mı. Yalnızca üye no, ad ve sıra
/// (TC/telefon yok). Güzergah dışı haneler için hane aramasını (<c>GET /api/households?search=</c>) kullanın; kayıt <c>isOffRoute</c> işaretlenir.
/// </summary>
[RequirePermission(Perm.Milk.Create)]
public sealed record GetMyMilkRouteQuery(DateOnly? Date) : IQuery<MyRouteListDto>;

internal sealed class GetMyMilkRouteHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : IQueryHandler<GetMyMilkRouteQuery, MyRouteListDto>
{
    public async Task<MyRouteListDto> Handle(GetMyMilkRouteQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var date = q.Date ?? TurkeyTime.ToLocalDate(time.GetUtcNow());
        var routes = await db.MilkRoutes.AsNoTracking().Where(r => r.IsActive && db.MilkRouteCollectors.Any(c => c.RouteId == r.Id && c.UserId == me))
            .OrderBy(r => r.Name).ToListAsync(ct);
        var routeIds = routes.Select(r => r.Id).ToList();
        var rows = await db.MilkRouteHouseholds.AsNoTracking().Where(rh => routeIds.Contains(rh.RouteId))
            .Join(db.Households.Where(h => h.Status == HouseholdStatus.Active), rh => rh.HouseholdId, h => h.Id,
                (rh, h) => new { rh.RouteId, rh.SortOrder, HouseholdId = h.Id, h.MemberNo, h.DisplayName })
            .OrderBy(x => x.SortOrder).ToListAsync(ct);
        var hIds = rows.Select(r => r.HouseholdId).ToList();
        var records = await db.MilkRecords.AsNoTracking().Where(r => r.CollectionDate == date && hIds.Contains(r.HouseholdId))
            .Select(r => new { r.Id, r.HouseholdId, r.Session, Kg = r.CorrectedKg ?? r.ReadKg }).ToListAsync(ct);

        MySessionStatusDto Status(Guid householdId, MilkSession s) =>
            records.FirstOrDefault(r => r.HouseholdId == householdId && r.Session == s) is { } rec ? new(true, rec.Id, rec.Kg) : new(false, null, null);

        var result = routes.Select(r => new MyRouteDto(r.Id, r.Name, rows.Where(x => x.RouteId == r.Id)
            .Select(x => new MyRouteHouseholdDto(x.HouseholdId, x.MemberNo, x.DisplayName, x.SortOrder, Status(x.HouseholdId, MilkSession.Morning), Status(x.HouseholdId, MilkSession.Evening))).ToList())).ToList();
        return new MyRouteListDto(date, result);
    }
}
