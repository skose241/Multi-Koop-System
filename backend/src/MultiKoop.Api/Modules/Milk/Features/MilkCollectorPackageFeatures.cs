using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Milk.Domain;

namespace MultiKoop.Api.Modules.Milk.Features;

/// <summary>Paketteki güzergah: çağıranın atandığı aktif güzergah; haneler güzergah sırasıyla (yalnızca aktif haneler).</summary>
public sealed record MilkPackageRouteDto(Guid Id, string Name, IReadOnlyList<Guid> HouseholdIds);

/// <summary>Paketteki hane: yalnızca kimlik, üye no ve ad (TC, telefon, bakiye, sorumlu bilgisi YOK).</summary>
public sealed record MilkPackageHouseholdDto(Guid Id, string MemberNo, string DisplayName);

/// <param name="ClientId">Yalnızca kaydı çağıran girdiyse dolu; başkasının kaydında null.</param>
/// <param name="MemberNo">Hane sonradan pasifleşmiş olsa da adı gösterebilmek için kayıtta da bulunur.</param>
/// <param name="Kg">Geçerli değer (düzeltilmişse düzeltilmiş, değilse okunan).</param>
/// <param name="CanCorrect">Kayıt ayrıntısındaki <c>canCorrect</c> ile aynı kural (yetki + dönem açık).</param>
public sealed record MilkPackageRecordDto(
    Guid Id, Guid? ClientId, Guid HouseholdId, string MemberNo, string DisplayName, DateOnly CollectionDate, MilkSession Session,
    decimal Kg, bool RecordedByMe, bool IsOffRoute, bool IsCorrected, bool CanCorrect);

/// <param name="ServerTime">Sunucu saati (UTC); istemci saat farkını anlamak için.</param>
/// <param name="Today">Türkiye günü.</param>
public sealed record MilkCollectorPackageDto(
    DateTimeOffset ServerTime, DateOnly Today, int MaxBackdateDays, decimal MaxKgPerSession, int MaxBatchSize,
    IReadOnlyList<MilkPackageRouteDto> Routes, IReadOnlyList<MilkPackageHouseholdDto> Households, IReadOnlyList<MilkPackageRecordDto> Records);

/// <summary>
/// Toplayıcı paketi (internetsiz toplama): telefonun tek istekle indirdiği veri. Güzergahlar (çağıranınki, aktif), TÜM aktif haneler (yalnızca üye no + ad,
/// üye no sırasıyla, sayfalamasız) ve <c>bugün - maxBackdateDays .. bugün</c> aralığındaki TÜM aktif hanelerin süt kayıtları (yedek toplayıcı güzergah dışı
/// hanede sağımın dolu olduğunu görsün). Başkasının kaydında toplayıcı kimliği/adı ve istemci UUID'si dönmez; tutar/fiyat hiç dönmez.
/// Çağıranın kendi girdiği kayıtlar hane sonradan pasifleşse de döner.
/// </summary>
[RequirePermission(Perm.Milk.Create)]
public sealed record GetMilkCollectorPackageQuery : IQuery<MilkCollectorPackageDto>;

internal sealed class GetMilkCollectorPackageHandler(AppDbContext db, ICurrentUser user, TimeProvider time, IOptions<MilkOptions> options)
    : IQueryHandler<GetMilkCollectorPackageQuery, MilkCollectorPackageDto>
{
    public async Task<MilkCollectorPackageDto> Handle(GetMilkCollectorPackageQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var opt = options.Value;
        var now = time.GetUtcNow();
        var today = TurkeyTime.ToLocalDate(now);
        var from = today.AddDays(-opt.MaxBackdateDays);

        var households = await db.Households.AsNoTracking().Where(h => h.Status == HouseholdStatus.Active).OrderBy(h => h.MemberNo)
            .Select(h => new MilkPackageHouseholdDto(h.Id, h.MemberNo, h.DisplayName)).ToListAsync(ct);
        var activeIds = households.Select(h => h.Id).ToHashSet();

        var routes = await db.MilkRoutes.AsNoTracking().Where(r => r.IsActive && db.MilkRouteCollectors.Any(c => c.RouteId == r.Id && c.UserId == me))
            .OrderBy(r => r.Name).Select(r => new { r.Id, r.Name }).ToListAsync(ct);
        var routeIds = routes.Select(r => r.Id).ToList();
        var routeRows = await db.MilkRouteHouseholds.AsNoTracking().Where(rh => routeIds.Contains(rh.RouteId))
            .Join(db.Households.Where(h => h.Status == HouseholdStatus.Active), rh => rh.HouseholdId, h => h.Id, (rh, h) => new { rh.RouteId, rh.SortOrder, rh.HouseholdId })
            .OrderBy(x => x.SortOrder).ToListAsync(ct);

        // Aktif hanelerin tüm kayıtları + çağıranın kendi kayıtları (hane sonradan pasifleşmiş olsa da).
        var records = await db.MilkRecords.AsNoTracking()
            .Where(r => r.CollectionDate >= from && r.CollectionDate <= today
                && (r.CollectorUserId == me || db.Households.Any(h => h.Id == r.HouseholdId && h.Status == HouseholdStatus.Active)))
            .OrderBy(r => r.CollectionDate).ThenBy(r => r.Session).ThenBy(r => r.CreatedAt).ThenBy(r => r.Id).ToListAsync(ct);

        var names = households.ToDictionary(h => h.Id);
        var missing = records.Select(r => r.HouseholdId).Where(id => !activeIds.Contains(id)).Distinct().ToList();
        if (missing.Count > 0)
            foreach (var h in await db.Households.AsNoTracking().Where(h => missing.Contains(h.Id)).Select(h => new MilkPackageHouseholdDto(h.Id, h.MemberNo, h.DisplayName)).ToListAsync(ct))
                names[h.Id] = h;

        var states = await MilkCorrectability.LoadStates(db, records, ct);
        var dtos = records.Select(r =>
        {
            var mine = r.CollectorUserId == me;
            var h = names.GetValueOrDefault(r.HouseholdId);
            return new MilkPackageRecordDto(r.Id, mine ? r.ClientId : null, r.HouseholdId, h?.MemberNo ?? "", h?.DisplayName ?? "", r.CollectionDate, r.Session,
                r.EffectiveKg, mine, r.IsOffRoute, r.Revision > 0,
                MilkCorrectability.CanCorrect(user, r, states.GetValueOrDefault(r.Id), now, opt.MaxBackdateDays));
        }).ToList();

        return new MilkCollectorPackageDto(now, today, opt.MaxBackdateDays, opt.MaxKgPerSession, opt.MaxBatchSize,
            routes.Select(r => new MilkPackageRouteDto(r.Id, r.Name, routeRows.Where(x => x.RouteId == r.Id).Select(x => x.HouseholdId).ToList())).ToList(),
            households, dtos);
    }
}
