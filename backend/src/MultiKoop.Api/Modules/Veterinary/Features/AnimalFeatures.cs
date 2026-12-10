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

public enum AnimalOwnerKind { Household, Customer }

/// <summary>
/// Sahip. <c>Kind = Customer</c> "üye dışı müşteri" bayrağıdır: müşterinin kimliği ve adı YALNIZCA onu kaydeden veterinere döner (başkasında CustomerId/Name null).
/// </summary>
public sealed record AnimalOwnerDto(AnimalOwnerKind Kind, Guid? HouseholdId, Guid? CustomerId, string? MemberNo, string? Name);

/// <param name="Notes">Çağıran veterinerin KENDİNE ÖZEL hayvan notu (başka veteriner/çiftçi görmez); çiftçi görünümünde null.</param>
public sealed record AnimalDto(
    Guid Id, string EarTag, AnimalSpecies Species, string? Breed, AnimalSex Sex, DateOnly? BirthDate, string? Name, string? Notes,
    AnimalStatus Status, DateOnly? StatusDate, AnimalOwnerDto Owner, TurkvetSyncStatus TurkvetStatus, DateTimeOffset? TurkvetSyncedAt, DateTimeOffset CreatedAt);

public sealed record AnimalOwnershipDto(AnimalOwnerDto Owner, DateTimeOffset ValidFrom, DateTimeOffset? ValidTo, string ChangedByName, string? Note);

public sealed record AnimalDetailDto(AnimalDto Animal, IReadOnlyList<AnimalOwnershipDto> OwnershipHistory);

internal static class AnimalMapper
{
    public static async Task<List<AnimalDto>> ToDtos(AppDbContext db, Guid? me, IReadOnlyList<Animal> animals, bool includeNotes, CancellationToken ct)
    {
        var resolver = await VetPartyResolver.Load(db, me ?? Guid.Empty, animals.Select(a => a.OwnerHouseholdId), animals.Select(a => a.OwnerCustomerId), ct);
        var notes = new Dictionary<Guid, string>();
        if (includeNotes && me is { } vet)
        {
            var ids = animals.Select(a => a.Id).ToList();
            notes = await db.VetAnimalNotes.AsNoTracking().Where(n => n.VetUserId == vet && ids.Contains(n.AnimalId)).ToDictionaryAsync(n => n.AnimalId, n => n.Notes, ct);
        }
        return animals.Select(a => new AnimalDto(a.Id, a.EarTag, a.Species, a.Breed, a.Sex, a.BirthDate, a.Name, notes.GetValueOrDefault(a.Id), a.Status, a.StatusDate,
            Owner(resolver, a.OwnerHouseholdId, a.OwnerCustomerId), a.TurkvetStatus, a.TurkvetSyncedAt, a.CreatedAt)).ToList();
    }

    public static AnimalOwnerDto Owner(VetPartyResolver resolver, Guid? householdId, Guid? customerId)
    {
        if (householdId is { } h)
        {
            var p = resolver.Party(h, null, revealPhone: false);
            return new AnimalOwnerDto(AnimalOwnerKind.Household, h, null, p.MemberNo, p.Name);
        }
        // Üye dışı müşteri: yalnızca kendi müşterim ise kimlik/ad döner; başkasının müşterisi için yalnızca "müşteri" bayrağı (Kind).
        return resolver.OwnsCustomer(customerId!.Value)
            ? new AnimalOwnerDto(AnimalOwnerKind.Customer, null, customerId, null, resolver.Party(null, customerId, revealPhone: false).Name)
            : new AnimalOwnerDto(AnimalOwnerKind.Customer, null, null, null, null);
    }

    public static async Task<Animal> Load(AppDbContext db, Guid id, CancellationToken ct) =>
        await db.Animals.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw VetAccess.NotFound("Hayvan");

    /// <summary>
    /// Yazma için yükler. Üye dışı müşterinin hayvanı KORUMALIDIR: güncelleme/durum/sahip değişikliği yalnızca müşteriyi kaydeden veterinere açıktır;
    /// diğerleri 404 alır (hayvanın varlığı ve müşterisi sızmaz). Üye hanelerinin hayvanları ortaktır.
    /// </summary>
    public static async Task<Animal> LoadForWrite(AppDbContext db, Guid me, Guid id, CancellationToken ct)
    {
        var animal = await Load(db, id, ct);
        if (animal.OwnerCustomerId is { } cid && !await db.VetCustomers.AsNoTracking().AnyAsync(c => c.Id == cid && c.VetUserId == me, ct))
            throw VetAccess.NotFound("Hayvan");
        return animal;
    }

    /// <summary>Çağıran veterinerin kendine özel notunu yazar (boşsa siler).</summary>
    public static async Task SetNote(AppDbContext db, Guid me, Guid animalId, string? notes, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.VetAnimalNotes.FirstOrDefaultAsync(n => n.AnimalId == animalId && n.VetUserId == me, ct);
        if (string.IsNullOrWhiteSpace(notes)) { if (existing is not null) db.VetAnimalNotes.Remove(existing); return; }
        if (existing is null) db.VetAnimalNotes.Add(new VetAnimalNote { AnimalId = animalId, VetUserId = me, Notes = notes.Trim(), UpdatedAt = now });
        else { existing.Notes = notes.Trim(); existing.UpdatedAt = now; }
    }

    /// <summary>Sahip müşteri/hane çözülür (müşteri çağıran veterinerin olmalı).</summary>
    public static Task<VetParty> ResolveOwner(AppDbContext db, Guid me, Guid? householdId, Guid? customerId, CancellationToken ct) =>
        VetAccess.ResolveParty(db, me, householdId, customerId, requireActiveCustomer: false, ct);
}

internal static class AnimalRules
{
    public static IRuleBuilderOptions<T, string> ValidEarTag<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().WithMessage("Küpe numarası gerekli.")
            .Must(v => EarTag.IsValid(EarTag.Normalize(v))).WithMessage("Küpe numarası 4-20 karakter olmalı (harf, rakam, tire; boşluklar yok sayılır).");
}

// ---- Hayvan oluşturma ----
/// <summary>Hayvan kaydı (veteriner). Küpe numarası tekildir (boşluksuz, büyük harf). Sahip: hane YA DA kendi üye dışı müşterisi.</summary>
[RequirePermission(Perm.Vet.AnimalsManage)]
public sealed record CreateAnimalCommand(
    string EarTag, AnimalSpecies Species, string? Breed, AnimalSex Sex, DateOnly? BirthDate, string? Name, string? Notes,
    Guid? OwnerHouseholdId, Guid? OwnerCustomerId) : ICommand<AnimalDto>, IOnBehalfOfHousehold
{
    public Guid? OnBehalfOfHouseholdId => OwnerHouseholdId;
}

internal sealed class CreateAnimalValidator : AbstractValidator<CreateAnimalCommand>
{
    public CreateAnimalValidator(TimeProvider time)
    {
        RuleFor(x => x.EarTag).ValidEarTag();
        RuleFor(x => x.Species).IsInEnum();
        RuleFor(x => x.Sex).IsInEnum();
        RuleFor(x => x.BirthDate).Must(d => d is null || d <= TurkeyTime.ToLocalDate(time.GetUtcNow())).WithMessage("Doğum tarihi gelecekte olamaz.");
        RuleFor(x => x.Breed).MaximumLength(60);
        RuleFor(x => x.Name).MaximumLength(60);
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

internal sealed class CreateAnimalHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<CreateAnimalCommand, AnimalDto>
{
    public async Task<AnimalDto> Handle(CreateAnimalCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var tag = EarTag.Normalize(c.EarTag);
        var owner = await AnimalMapper.ResolveOwner(db, me, c.OwnerHouseholdId, c.OwnerCustomerId, ct);
        if (await db.Animals.AnyAsync(a => a.EarTag == tag, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu küpe numarası zaten kayıtlı.", StatusCodes.Status409Conflict);

        var now = time.GetUtcNow();
        var animal = new Animal
        {
            Id = Guid.CreateVersion7(), EarTag = tag, Species = c.Species, Breed = Clean(c.Breed), Sex = c.Sex, BirthDate = c.BirthDate, Name = Clean(c.Name),
            OwnerHouseholdId = owner.HouseholdId, OwnerCustomerId = owner.CustomerId, CreatedByUserId = me, CreatedAt = now, UpdatedAt = now,
        };
        db.Animals.Add(animal);
        db.AnimalOwnerships.Add(new AnimalOwnership { Id = Guid.CreateVersion7(), AnimalId = animal.Id, HouseholdId = owner.HouseholdId, CustomerId = owner.CustomerId, ValidFrom = now, ChangedByUserId = me, Note = "Kayıt" });
        await AnimalMapper.SetNote(db, me, animal.Id, c.Notes, now, ct);
        await db.SaveChangesAsync(ct);
        return (await AnimalMapper.ToDtos(db, me, [animal], true, ct))[0];
    }

    internal static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

// ---- Hayvan düzenleme ----
/// <summary>Hayvan bilgilerini düzenler (küpe numarası düzeltmesi dahil). Hayvan kayıtları veterinerler arasında ortaktır.</summary>
[RequirePermission(Perm.Vet.AnimalsManage)]
public sealed record UpdateAnimalCommand(
    Guid Id, string EarTag, AnimalSpecies Species, string? Breed, AnimalSex Sex, DateOnly? BirthDate, string? Name, string? Notes) : ICommand<AnimalDto>;

internal sealed class UpdateAnimalValidator : AbstractValidator<UpdateAnimalCommand>
{
    public UpdateAnimalValidator(TimeProvider time)
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.EarTag).ValidEarTag();
        RuleFor(x => x.Species).IsInEnum();
        RuleFor(x => x.Sex).IsInEnum();
        RuleFor(x => x.BirthDate).Must(d => d is null || d <= TurkeyTime.ToLocalDate(time.GetUtcNow())).WithMessage("Doğum tarihi gelecekte olamaz.");
        RuleFor(x => x.Breed).MaximumLength(60);
        RuleFor(x => x.Name).MaximumLength(60);
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

internal sealed class UpdateAnimalHandler(AppDbContext db, ICurrentUser user, TimeProvider time, IAuditContext audit) : ICommandHandler<UpdateAnimalCommand, AnimalDto>
{
    public async Task<AnimalDto> Handle(UpdateAnimalCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var animal = await AnimalMapper.LoadForWrite(db, me, c.Id, ct);
        audit.OnBehalfOfHouseholdId = animal.OwnerHouseholdId;
        var tag = EarTag.Normalize(c.EarTag);
        if (tag != animal.EarTag && await db.Animals.AnyAsync(a => a.EarTag == tag && a.Id != animal.Id, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu küpe numarası başka bir hayvana kayıtlı.", StatusCodes.Status409Conflict);
        animal.EarTag = tag; animal.Species = c.Species; animal.Breed = CreateAnimalHandler.Clean(c.Breed); animal.Sex = c.Sex;
        animal.BirthDate = c.BirthDate; animal.Name = CreateAnimalHandler.Clean(c.Name);
        animal.UpdatedAt = time.GetUtcNow();
        await AnimalMapper.SetNote(db, me, animal.Id, c.Notes, animal.UpdatedAt, ct);
        await db.SaveChangesAsync(ct);
        return (await AnimalMapper.ToDtos(db, user.UserId, [animal], true, ct))[0];
    }
}

// ---- Durum (satıldı / öldü / kesildi) ----
/// <summary>Hayvanın durumunu tarihiyle değiştirir. Aktif durumda tarih boş olmalı; diğerlerinde zorunludur (gelecekte olamaz).</summary>
[RequirePermission(Perm.Vet.AnimalsManage)]
public sealed record SetAnimalStatusCommand(Guid Id, AnimalStatus Status, DateOnly? StatusDate) : ICommand<AnimalDto>;

internal sealed class SetAnimalStatusValidator : AbstractValidator<SetAnimalStatusCommand>
{
    public SetAnimalStatusValidator(TimeProvider time)
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x).Must(x => x.Status == AnimalStatus.Active ? x.StatusDate is null : x.StatusDate is not null)
            .WithMessage("Durum tarihi: aktif hayvanda boş, satıldı/öldü/kesildi için zorunlu.").OverridePropertyName("statusDate");
        RuleFor(x => x.StatusDate).Must(d => d is null || d <= TurkeyTime.ToLocalDate(time.GetUtcNow())).WithMessage("Durum tarihi gelecekte olamaz.");
    }
}

internal sealed class SetAnimalStatusHandler(AppDbContext db, ICurrentUser user, TimeProvider time, IAuditContext audit) : ICommandHandler<SetAnimalStatusCommand, AnimalDto>
{
    public async Task<AnimalDto> Handle(SetAnimalStatusCommand c, CancellationToken ct)
    {
        var animal = await AnimalMapper.LoadForWrite(db, user.UserId!.Value, c.Id, ct);
        audit.OnBehalfOfHouseholdId = animal.OwnerHouseholdId;
        animal.Status = c.Status; animal.StatusDate = c.Status == AnimalStatus.Active ? null : c.StatusDate; animal.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return (await AnimalMapper.ToDtos(db, user.UserId, [animal], true, ct))[0];
    }
}

// ---- Sahip değişikliği ----
/// <summary>Hayvanın sahibini değiştirir (hane ya da kendi üye dışı müşterisi). Önceki sahiplik kapanır, geçmişte tarihiyle kalır.</summary>
[RequirePermission(Perm.Vet.AnimalsManage)]
public sealed record ChangeAnimalOwnerCommand(Guid Id, Guid? OwnerHouseholdId, Guid? OwnerCustomerId, string? Note) : ICommand<AnimalDetailDto>, IOnBehalfOfHousehold
{
    public Guid? OnBehalfOfHouseholdId => OwnerHouseholdId;
}

internal sealed class ChangeAnimalOwnerValidator : AbstractValidator<ChangeAnimalOwnerCommand>
{
    public ChangeAnimalOwnerValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x).Must(x => (x.OwnerHouseholdId is null) != (x.OwnerCustomerId is null)).WithMessage("Sahip olarak hane ya da üye dışı müşteriden tam biri seçilmelidir.").OverridePropertyName("owner");
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

internal sealed class ChangeAnimalOwnerHandler(AppDbContext db, ICurrentUser user, TimeProvider time)
    : ICommandHandler<ChangeAnimalOwnerCommand, AnimalDetailDto>
{
    public async Task<AnimalDetailDto> Handle(ChangeAnimalOwnerCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var animal = await AnimalMapper.LoadForWrite(db, me, c.Id, ct);
        var owner = await AnimalMapper.ResolveOwner(db, me, c.OwnerHouseholdId, c.OwnerCustomerId, ct);
        if (animal.OwnerHouseholdId == owner.HouseholdId && animal.OwnerCustomerId == owner.CustomerId)
            throw new ApiException(ApiErrorCodes.Conflict, "Hayvan zaten bu sahibe kayıtlı.", StatusCodes.Status409Conflict);

        var now = time.GetUtcNow();
        var current = await db.AnimalOwnerships.FirstOrDefaultAsync(o => o.AnimalId == animal.Id && o.ValidTo == null, ct);
        if (current is not null) current.ValidTo = now;
        await db.SaveChangesAsync(ct); // kısmi tekil indeks (tek güncel sahiplik): önce eski kapanır
        db.AnimalOwnerships.Add(new AnimalOwnership
        {
            Id = Guid.CreateVersion7(), AnimalId = animal.Id, HouseholdId = owner.HouseholdId, CustomerId = owner.CustomerId, ValidFrom = now, ChangedByUserId = me,
            Note = CreateAnimalHandler.Clean(c.Note),
        });
        animal.OwnerHouseholdId = owner.HouseholdId; animal.OwnerCustomerId = owner.CustomerId; animal.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return await db.Detail(me, animal.Id, ct);
    }
}

// ---- Liste / ayrıntı (veteriner) ----
/// <summary>Hayvan listesi (veteriner; tüm hayvanlar ortaktır). Başka veterinerin üye dışı müşterisine ait hayvanın sahip adı görünmez.</summary>
[RequirePermission(Perm.Vet.AnimalsManage)]
public sealed record ListAnimalsQuery(
    string? Search, AnimalSpecies? Species, AnimalStatus? Status, Guid? HouseholdId, Guid? CustomerId, int Page = 1, int PageSize = 20) : IQuery<PagedResult<AnimalDto>>;

internal sealed class ListAnimalsHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<ListAnimalsQuery, PagedResult<AnimalDto>>
{
    public async Task<PagedResult<AnimalDto>> Handle(ListAnimalsQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var query = db.Animals.AsNoTracking().AsQueryable();
        if (q.Species is { } sp) query = query.Where(a => a.Species == sp);
        if (q.Status is { } st) query = query.Where(a => a.Status == st);
        if (q.HouseholdId is { } h) query = query.Where(a => a.OwnerHouseholdId == h);
        if (q.CustomerId is { } cid)
        {
            // Yalnızca kendi müşterisi: başkasının müşteri kimliğiyle sorgu boş döner (varlığı sızmaz).
            var mine = await db.VetCustomers.AsNoTracking().AnyAsync(x => x.Id == cid && x.VetUserId == me, ct);
            query = mine ? query.Where(a => a.OwnerCustomerId == cid) : query.Where(_ => false);
        }
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var normalized = EarTag.Normalize(q.Search);
            var pattern = Paging.LikePattern(q.Search);
            var tagPattern = Paging.LikePattern(normalized);
            query = query.Where(a => EF.Functions.ILike(a.EarTag, tagPattern) || (a.Name != null && EF.Functions.ILike(a.Name, pattern))
                || (a.OwnerHouseholdId != null && db.Households.Any(x => x.Id == a.OwnerHouseholdId && (EF.Functions.ILike(x.MemberNo, pattern) || EF.Functions.ILike(x.DisplayName, pattern))))
                || (a.OwnerCustomerId != null && db.VetCustomers.Any(x => x.Id == a.OwnerCustomerId && x.VetUserId == me && EF.Functions.ILike(x.Name, pattern))));
        }
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(a => a.EarTag).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<AnimalDto>(await AnimalMapper.ToDtos(db, me, rows, true, ct), page, size, total);
    }
}

[RequirePermission(Perm.Vet.AnimalsManage)]
public sealed record GetAnimalQuery(Guid Id) : IQuery<AnimalDetailDto>;

internal sealed class GetAnimalHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<GetAnimalQuery, AnimalDetailDto>
{
    public Task<AnimalDetailDto> Handle(GetAnimalQuery q, CancellationToken ct) => db.Detail(user.UserId!.Value, q.Id, ct);
}

internal static class AnimalDetailExtensions
{
    public static async Task<AnimalDetailDto> Detail(this AppDbContext db, Guid me, Guid id, CancellationToken ct)
    {
        var animal = await db.Animals.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw VetAccess.NotFound("Hayvan");
        var history = await db.AnimalOwnerships.AsNoTracking().Where(o => o.AnimalId == animal.Id).OrderBy(o => o.ValidFrom).ThenBy(o => o.Id).ToListAsync(ct);
        var resolver = await VetPartyResolver.Load(db, me, history.Select(o => o.HouseholdId), history.Select(o => o.CustomerId), ct);
        var userIds = history.Select(o => o.ChangedByUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        return new AnimalDetailDto((await AnimalMapper.ToDtos(db, me, [animal], true, ct))[0],
            history.Select(o => new AnimalOwnershipDto(AnimalMapper.Owner(resolver, o.HouseholdId, o.CustomerId), o.ValidFrom, o.ValidTo,
                names.GetValueOrDefault(o.ChangedByUserId) ?? "", o.ChangedByUserId == me ? o.Note : null)).ToList()); // not yalnızca değişikliği yapan veterinere
    }
}
