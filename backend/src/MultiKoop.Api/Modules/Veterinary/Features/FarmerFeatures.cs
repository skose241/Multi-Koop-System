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

// Çiftçi (kendi hanesi) görünümü. Hanenin TÜM işlemleri (birden çok veterinerden gelebilir) görünür; veterinerin İÇ NOTU ve ödeme ayrıntıları
// (yöntem/not) hiçbir yerde dönmez. İptal edilmiş işlemler görünmez. Başkasının hanesi 404.

/// <param name="VeterinarianName">Veterinerin adı (çiftçi hangi veterinerin yaptığını görür).</param>
public sealed record MyVetRecordDto(
    Guid Id, DateTimeOffset PerformedAt, string VeterinarianName, string Description, IReadOnlyList<MyVetLineDto> Lines, IReadOnlyList<VetAnimalRefDto> Animals,
    decimal Total, decimal PaidAmount, decimal Outstanding, VetPaymentStatus PaymentStatus, DateOnly? NextCheckDate, VetCheckKind? NextCheckKind);

/// <summary>Çiftçi görünümünde kalem: fiyat listesi kimliği yoktur (veterinerin iç yapısı sızmaz).</summary>
public sealed record MyVetLineDto(VetItemKind Kind, string Name, VetUnit Unit, decimal Quantity, decimal UnitPrice, decimal Amount);

/// <summary>Önceki sahiplik dönemindeki ilaç (ad + miktar; fiyat yok).</summary>
public sealed record MyPastMedicineDto(string Name, VetUnit Unit, decimal Quantity);

/// <summary>
/// Hayvanın BAŞKA hanelere (önceki sahiplere) yazılmış tedavi geçmişi: yalnızca tarih, işlem açıklaması ve ilaç adı/miktarı.
/// Tutar, fiyat, ödeme durumu, iç not, veteriner notu ve önceki sahibin kimliği YOKTUR.
/// </summary>
public sealed record MyAnimalPastRecordDto(DateTimeOffset PerformedAt, string? Description, IReadOnlyList<MyPastMedicineDto> Medicines);

public sealed record MyAnimalDetailDto(AnimalDto Animal, IReadOnlyList<MyVetRecordDto> Records, IReadOnlyList<MyAnimalPastRecordDto> PreviousHistory);

public sealed record MyUpcomingCheckDto(Guid RecordId, DateOnly CheckDate, VetCheckKind CheckKind, IReadOnlyList<VetAnimalRefDto> Animals, string VeterinarianName);

internal static class MyVetLoader
{
    public static Guid HouseholdOf(ICurrentUser user) =>
        user.HouseholdId ?? throw new ApiException(ApiErrorCodes.NotFound, "Hane bulunamadı.", StatusCodes.Status404NotFound);

    public static async Task<List<MyVetRecordDto>> ToDtos(AppDbContext db, IReadOnlyList<VetRecord> records, CancellationToken ct)
    {
        var ids = records.Select(r => r.Id).ToList();
        var paid = await VetAccess.PaidByRecord(db, ids, ct);
        var lines = (await db.VetRecordLines.AsNoTracking().Where(l => ids.Contains(l.RecordId)).OrderBy(l => l.SortOrder).ToListAsync(ct))
            .GroupBy(l => l.RecordId).ToDictionary(g => g.Key, g => g.Select(l => new MyVetLineDto(l.Kind, l.Name, l.Unit, l.Quantity, l.UnitPrice, l.Amount)).ToList());
        var animals = (await db.VetRecordAnimals.AsNoTracking().Where(a => ids.Contains(a.RecordId)).Join(db.Animals, a => a.AnimalId, x => x.Id, (a, x) => new { a.RecordId, Ref = new VetAnimalRefDto(x.Id, x.EarTag) }).ToListAsync(ct))
            .GroupBy(x => x.RecordId).ToDictionary(g => g.Key, g => g.Select(x => x.Ref).OrderBy(x => x.EarTag).ToList());
        var vetIds = records.Select(r => r.VetUserId).Distinct().ToList();
        var vets = await db.Users.AsNoTracking().Where(u => vetIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        return records.Select(r =>
        {
            var p = paid.GetValueOrDefault(r.Id);
            return new MyVetRecordDto(r.Id, r.PerformedAt, vets.GetValueOrDefault(r.VetUserId) ?? "", r.Description, lines.GetValueOrDefault(r.Id) ?? [], animals.GetValueOrDefault(r.Id) ?? [],
                r.Total, p, VetCalculator.Outstanding(r.Total, p), VetCalculator.PaymentStatus(r.Total, p), r.NextCheckDate, r.NextCheckKind);
        }).ToList();
    }

    public static IQueryable<VetRecord> Own(AppDbContext db, Guid householdId) =>
        db.VetRecords.AsNoTracking().Where(r => r.HouseholdId == householdId && r.Status == VetRecordStatus.Active);
}

/// <summary>Hayvanlarım (hanemin güncel hayvanları). Veterinerin hayvan notu çiftçiye gösterilmez.</summary>
[RequirePermission(Perm.Vet.AnimalsViewOwn)]
public sealed record ListMyAnimalsQuery(AnimalStatus? Status, int Page = 1, int PageSize = 50) : IQuery<PagedResult<AnimalDto>>;

internal sealed class ListMyAnimalsHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<ListMyAnimalsQuery, PagedResult<AnimalDto>>
{
    public async Task<PagedResult<AnimalDto>> Handle(ListMyAnimalsQuery q, CancellationToken ct)
    {
        var hid = MyVetLoader.HouseholdOf(user);
        var query = db.Animals.AsNoTracking().Where(a => a.OwnerHouseholdId == hid);
        if (q.Status is { } s) query = query.Where(a => a.Status == s);
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(a => a.EarTag).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<AnimalDto>(await AnimalMapper.ToDtos(db, null, rows, includeNotes: false, ct), page, size, total);
    }
}

/// <summary>
/// Hayvanım: hanemin işlemleri (tarih, işlem, ilaçlar, tutar, ödeme durumu) + hayvanın önceki sahiplerine yazılmış tedavi geçmişi
/// (yalnızca tarih, açıklama, ilaç adı/miktarı). Hayvan şu an hanemin değilse 404 (satılan hayvanın işlemlerini eski sahip /my/records üzerinden görür).
/// </summary>
[RequirePermission(Perm.Vet.AnimalsViewOwn)]
public sealed record GetMyAnimalQuery(Guid Id) : IQuery<MyAnimalDetailDto>;

internal sealed class GetMyAnimalHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<GetMyAnimalQuery, MyAnimalDetailDto>
{
    public async Task<MyAnimalDetailDto> Handle(GetMyAnimalQuery q, CancellationToken ct)
    {
        var hid = MyVetLoader.HouseholdOf(user);
        var animal = await db.Animals.AsNoTracking().FirstOrDefaultAsync(a => a.Id == q.Id && a.OwnerHouseholdId == hid, ct) ?? throw VetAccess.NotFound("Hayvan");
        var records = await MyVetLoader.Own(db, hid).Where(r => db.VetRecordAnimals.Any(a => a.RecordId == r.Id && a.AnimalId == animal.Id))
            .OrderByDescending(r => r.PerformedAt).ThenByDescending(r => r.Id).Take(200).ToListAsync(ct);
        // Dönem ayrımı sahiplik geçmişiyle: yalnızca bu hanenin ŞİMDİKİ döneminden ÖNCEKİ, BAŞKA sahiplerin dönemlerinde yapılmış işlemler.
        // Hanenin kendi önceki dönemi (A->B->A) zaten `records` içindedir (hane bazlı mali kayıt); burada tekrarlanmaz.
        var periods = await db.AnimalOwnerships.AsNoTracking().Where(o => o.AnimalId == animal.Id).OrderBy(o => o.ValidFrom).ToListAsync(ct);
        var current = periods.LastOrDefault(o => o.ValidTo == null && o.HouseholdId == hid);
        var earlier = current is null ? [] : periods.Where(o => o.ValidTo != null && o.ValidTo <= current.ValidFrom && o.HouseholdId != hid).ToList();
        var history = new List<MyAnimalPastRecordDto>();
        if (earlier.Count > 0)
        {
            var from = earlier.Min(o => o.ValidFrom); var to = earlier.Max(o => o.ValidTo!.Value);
            var past = await db.VetRecords.AsNoTracking().Where(r => r.Status == VetRecordStatus.Active && r.HouseholdId != hid && r.PerformedAt >= from && r.PerformedAt < to
                    && db.VetRecordAnimals.Any(a => a.RecordId == r.Id && a.AnimalId == animal.Id))
                .OrderByDescending(r => r.PerformedAt).ThenByDescending(r => r.Id).Take(200).Select(r => new { r.Id, r.PerformedAt, r.Description }).ToListAsync(ct);
            var pastIds = past.Select(p => p.Id).ToList();
            var medicines = (await db.VetRecordLines.AsNoTracking().Where(l => pastIds.Contains(l.RecordId) && l.Kind == VetItemKind.Medicine).OrderBy(l => l.SortOrder).ToListAsync(ct))
                .GroupBy(l => l.RecordId).ToDictionary(g => g.Key, g => g.Select(l => new MyPastMedicineDto(l.Name, l.Unit, l.Quantity)).ToList());
            foreach (var p in past)
            {
                var period = earlier.FirstOrDefault(o => p.PerformedAt >= o.ValidFrom && p.PerformedAt < o.ValidTo);
                if (period is null) continue; // hiçbir önceki başka-sahip döneminde değil (ör. hanenin kendi dönemi ya da sahipsiz zaman)
                // Üye dışı müşteri döneminde serbest metin müşteri bilgisi taşıyabilir: açıklama verilmez.
                history.Add(new MyAnimalPastRecordDto(p.PerformedAt, period.CustomerId is not null ? null : p.Description, medicines.GetValueOrDefault(p.Id) ?? []));
            }
        }
        return new MyAnimalDetailDto((await AnimalMapper.ToDtos(db, null, [animal], includeNotes: false, ct))[0], await MyVetLoader.ToDtos(db, records, ct), history);
    }
}

/// <summary>Hanemin veteriner işlemleri (tüm veterinerlerden; en yeni önce): tarih aralığı ve hayvan süzgeçli.</summary>
[RequirePermission(Perm.Vet.RecordsViewOwn)]
public sealed record ListMyVetRecordsQuery(DateOnly? From, DateOnly? To, Guid? AnimalId, int Page = 1, int PageSize = 20) : IQuery<PagedResult<MyVetRecordDto>>;

internal sealed class ListMyVetRecordsHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<ListMyVetRecordsQuery, PagedResult<MyVetRecordDto>>
{
    public async Task<PagedResult<MyVetRecordDto>> Handle(ListMyVetRecordsQuery q, CancellationToken ct)
    {
        var hid = MyVetLoader.HouseholdOf(user);
        if (q.From is { } f && q.To is { } t && f > t) throw new ApiException(ApiErrorCodes.BadRequest, "Başlangıç tarihi bitişten sonra olamaz.");
        var query = VetRecordFilters.ByDates(MyVetLoader.Own(db, hid), q.From, q.To);
        if (q.AnimalId is { } aid) query = query.Where(r => db.VetRecordAnimals.Any(a => a.RecordId == r.Id && a.AnimalId == aid));
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var count = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(r => r.PerformedAt).ThenByDescending(r => r.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<MyVetRecordDto>(await MyVetLoader.ToDtos(db, rows, ct), page, size, count);
    }
}

[RequirePermission(Perm.Vet.RecordsViewOwn)]
public sealed record GetMyVetRecordQuery(Guid Id) : IQuery<MyVetRecordDto>;

internal sealed class GetMyVetRecordHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<GetMyVetRecordQuery, MyVetRecordDto>
{
    public async Task<MyVetRecordDto> Handle(GetMyVetRecordQuery q, CancellationToken ct)
    {
        var hid = MyVetLoader.HouseholdOf(user);
        var record = await MyVetLoader.Own(db, hid).FirstOrDefaultAsync(r => r.Id == q.Id, ct) ?? throw VetAccess.NotFound("İşlem");
        return (await MyVetLoader.ToDtos(db, [record], ct))[0];
    }
}

/// <summary>Hanemin yaklaşan kontrolleri (varsayılan: bugünden 60 gün sonrasına kadar).</summary>
[RequirePermission(Perm.Vet.RecordsViewOwn)]
public sealed record ListMyUpcomingChecksQuery(int Days = 60) : IQuery<IReadOnlyList<MyUpcomingCheckDto>>;

internal sealed class ListMyUpcomingChecksHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : IQueryHandler<ListMyUpcomingChecksQuery, IReadOnlyList<MyUpcomingCheckDto>>
{
    public async Task<IReadOnlyList<MyUpcomingCheckDto>> Handle(ListMyUpcomingChecksQuery q, CancellationToken ct)
    {
        var hid = MyVetLoader.HouseholdOf(user);
        var today = TurkeyTime.ToLocalDate(time.GetUtcNow());
        var to = today.AddDays(Math.Clamp(q.Days, 1, 366));
        var records = await MyVetLoader.Own(db, hid).Where(r => r.NextCheckDate != null && r.NextCheckDate >= today && r.NextCheckDate <= to)
            .OrderBy(r => r.NextCheckDate).ThenBy(r => r.Id).Take(200).ToListAsync(ct);
        var dtos = await MyVetLoader.ToDtos(db, records, ct);
        var byId = dtos.ToDictionary(d => d.Id);
        return records.Select(r => new MyUpcomingCheckDto(r.Id, r.NextCheckDate!.Value, r.NextCheckKind ?? VetCheckKind.Checkup, byId[r.Id].Animals, byId[r.Id].VeterinarianName)).ToList();
    }
}
