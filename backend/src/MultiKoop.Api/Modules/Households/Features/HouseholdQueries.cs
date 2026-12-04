using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Modules.Households.Features;

/// <summary>Hane listesi. Arama: üye no veya ad (içerir). Yetkiye göre ayrıntı: tam / yalnızca ad+üye no / yalnızca kendi hanesi.</summary>
[RequirePermission(Perm.Households.View, Perm.Households.ViewBasic, Perm.Households.ViewOwn)]
public sealed record ListHouseholdsQuery(string? Search, HouseholdStatus? Status, int Page = 1, int PageSize = 20)
    : IQuery<PagedResult<HouseholdDto>>;

internal sealed class ListHouseholdsHandler(AppDbContext db, ICurrentUser user, INationalIdProtector protector)
    : IQueryHandler<ListHouseholdsQuery, PagedResult<HouseholdDto>>
{
    public async Task<PagedResult<HouseholdDto>> Handle(ListHouseholdsQuery q, CancellationToken ct)
    {
        var visibility = HouseholdAccess.VisibilityFor(user);
        var query = db.Households.AsNoTracking().AsQueryable();
        if (visibility == HouseholdVisibility.Own) query = query.Where(h => h.Id == user.HouseholdId);
        if (q.Status is { } status) query = query.Where(h => h.Status == status);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = Paging.LikePattern(q.Search);
            query = query.Where(h => EF.Functions.ILike(h.MemberNo, pattern) || EF.Functions.ILike(h.DisplayName, pattern));
        }

        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(h => h.MemberNo).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<HouseholdDto>(await HouseholdAccess.Project(db, protector, items, visibility, ct), page, size, total);
    }
}

[RequirePermission(Perm.Households.View, Perm.Households.ViewBasic, Perm.Households.ViewOwn)]
public sealed record GetHouseholdQuery(Guid Id) : IQuery<HouseholdDetailDto>;

internal sealed class GetHouseholdHandler(AppDbContext db, ICurrentUser user, INationalIdProtector protector)
    : IQueryHandler<GetHouseholdQuery, HouseholdDetailDto>
{
    public async Task<HouseholdDetailDto> Handle(GetHouseholdQuery q, CancellationToken ct)
    {
        var visibility = HouseholdAccess.VisibilityFor(user);
        // Yalnızca kendi hanesi kapsamındaki kullanıcı başka hanenin varlığını öğrenemez: 404.
        if (visibility == HouseholdVisibility.None || (visibility == HouseholdVisibility.Own && q.Id != user.HouseholdId))
            throw HouseholdAccess.NotFound();
        var household = await db.Households.AsNoTracking().FirstOrDefaultAsync(h => h.Id == q.Id, ct)
            ?? throw HouseholdAccess.NotFound();

        var dto = (await HouseholdAccess.Project(db, protector, [household], visibility, ct))[0];
        IReadOnlyList<ResponsibleHistoryDto>? history = null;
        if (visibility == HouseholdVisibility.Full)
        {
            var rows = await db.HouseholdResponsibles.AsNoTracking().Include(r => r.Person)
                .Where(r => r.HouseholdId == q.Id).OrderByDescending(r => r.ValidFrom).ToListAsync(ct);
            history = rows.Select(r => new ResponsibleHistoryDto(r.PersonId, r.Person.FullName,
                NationalId.Mask(protector.Decrypt(r.Person.NationalIdEncrypted)), r.ValidFrom, r.ValidTo)).ToList();
        }
        return new HouseholdDetailDto(dto, history);
    }
}
