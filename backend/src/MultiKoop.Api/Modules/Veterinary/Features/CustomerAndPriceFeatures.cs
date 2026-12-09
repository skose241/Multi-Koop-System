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
// Üye dışı müşteri (yalnızca kaydı oluşturan veteriner görür; telefon listelerde maskeli, ayrıntıda açık)
// =====================================================================================================

/// <param name="Phone">Listede maskeli (+90555***00), ayrıntıda tam; <see cref="PhoneIsMasked"/> hangisi olduğunu söyler.</param>
public sealed record VetCustomerDto(Guid Id, string Name, string Phone, bool PhoneIsMasked, string? Village, string? Note, bool IsActive, DateTimeOffset CreatedAt);

internal static class VetCustomerMapper
{
    public static VetCustomerDto ToDto(VetCustomer c, bool reveal) =>
        new(c.Id, c.Name, reveal ? c.Phone : VetAccess.MaskPhone(c.Phone), !reveal, c.Village, c.Note, c.IsActive, c.CreatedAt);

    public static string NormalizePhone(string phone) =>
        PhoneNumber.TryNormalize(phone, out var normalized) ? normalized : throw new ApiException(ApiErrorCodes.BadRequest, "Telefon numarası geçersiz (5XXXXXXXXX biçiminde cep telefonu).");

    public static async Task<VetCustomer> LoadMine(AppDbContext db, Guid me, Guid id, CancellationToken ct) =>
        await db.VetCustomers.FirstOrDefaultAsync(c => c.Id == id && c.VetUserId == me, ct) ?? throw VetAccess.NotFound("Müşteri");
}

internal static class VetCustomerRules
{
    public static void Apply<T>(AbstractValidator<T> v, Func<T, string?> name, Func<T, string?> phone, Func<T, string?> village, Func<T, string?> note)
    {
        v.RuleFor(x => name(x)).NotEmpty().WithMessage("Ad gerekli.").MaximumLength(100).OverridePropertyName("name");
        v.RuleFor(x => phone(x)).Must(p => PhoneNumber.TryNormalize(p, out _)).WithMessage("Telefon numarası geçersiz (5XXXXXXXXX biçiminde cep telefonu).").OverridePropertyName("phone");
        v.RuleFor(x => village(x)).MaximumLength(100).OverridePropertyName("village");
        v.RuleFor(x => note(x)).MaximumLength(300).OverridePropertyName("note");
    }
}

/// <summary>Üye dışı müşteri ekler (ad + telefon; isteğe bağlı köy/not). Müşteri yalnızca kaydı oluşturan veterinerin görebileceği bir kayıttır.</summary>
[RequirePermission(Perm.Vet.CustomersManage)]
public sealed record CreateVetCustomerCommand(string Name, string Phone, string? Village, string? Note) : ICommand<VetCustomerDto>;

internal sealed class CreateVetCustomerValidator : AbstractValidator<CreateVetCustomerCommand>
{
    public CreateVetCustomerValidator() => VetCustomerRules.Apply(this, x => x.Name, x => x.Phone, x => x.Village, x => x.Note);
}

internal sealed class CreateVetCustomerHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<CreateVetCustomerCommand, VetCustomerDto>
{
    public async Task<VetCustomerDto> Handle(CreateVetCustomerCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var phone = VetCustomerMapper.NormalizePhone(c.Phone);
        if (await db.VetCustomers.AnyAsync(x => x.VetUserId == me && x.Phone == phone, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu telefon numarasıyla kayıtlı bir müşteriniz zaten var.", StatusCodes.Status409Conflict);
        var now = time.GetUtcNow();
        var customer = new VetCustomer
        {
            Id = Guid.CreateVersion7(), VetUserId = me, Name = c.Name.Trim(), Phone = phone, Village = CreateAnimalHandler.Clean(c.Village), Note = CreateAnimalHandler.Clean(c.Note),
            CreatedAt = now, UpdatedAt = now,
        };
        db.VetCustomers.Add(customer);
        await db.SaveChangesAsync(ct);
        return VetCustomerMapper.ToDto(customer, reveal: true);
    }
}

[RequirePermission(Perm.Vet.CustomersManage)]
public sealed record UpdateVetCustomerCommand(Guid Id, string Name, string Phone, string? Village, string? Note, bool IsActive) : ICommand<VetCustomerDto>;

internal sealed class UpdateVetCustomerValidator : AbstractValidator<UpdateVetCustomerCommand>
{
    public UpdateVetCustomerValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        VetCustomerRules.Apply(this, x => x.Name, x => x.Phone, x => x.Village, x => x.Note);
    }
}

internal sealed class UpdateVetCustomerHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<UpdateVetCustomerCommand, VetCustomerDto>
{
    public async Task<VetCustomerDto> Handle(UpdateVetCustomerCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var customer = await VetCustomerMapper.LoadMine(db, me, c.Id, ct);
        var phone = VetCustomerMapper.NormalizePhone(c.Phone);
        if (phone != customer.Phone && await db.VetCustomers.AnyAsync(x => x.VetUserId == me && x.Phone == phone && x.Id != customer.Id, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu telefon numarasıyla kayıtlı bir müşteriniz zaten var.", StatusCodes.Status409Conflict);
        customer.Name = c.Name.Trim(); customer.Phone = phone; customer.Village = CreateAnimalHandler.Clean(c.Village); customer.Note = CreateAnimalHandler.Clean(c.Note);
        customer.IsActive = c.IsActive; customer.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return VetCustomerMapper.ToDto(customer, reveal: true);
    }
}

/// <summary>Kendi üye dışı müşterilerim (telefon maskeli). İşlem girerken müşteri seçmek için de kullanılır.</summary>
[RequirePermission(Perm.Vet.CustomersManage, Perm.Vet.RecordsManage)]
public sealed record ListVetCustomersQuery(string? Search, bool IncludeInactive, int Page = 1, int PageSize = 50) : IQuery<PagedResult<VetCustomerDto>>;

internal sealed class ListVetCustomersHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<ListVetCustomersQuery, PagedResult<VetCustomerDto>>
{
    public async Task<PagedResult<VetCustomerDto>> Handle(ListVetCustomersQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var query = db.VetCustomers.AsNoTracking().Where(c => c.VetUserId == me);
        if (!q.IncludeInactive) query = query.Where(c => c.IsActive);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = Paging.LikePattern(q.Search);
            // Arama telefonun son haneleriyle de yapılabilir (listede maskeli görünse de veteriner kendi müşterisini bulabilir).
            query = query.Where(c => EF.Functions.ILike(c.Name, pattern) || EF.Functions.ILike(c.Phone, pattern) || (c.Village != null && EF.Functions.ILike(c.Village, pattern)));
        }
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(c => c.Name).ThenBy(c => c.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<VetCustomerDto>(rows.Select(c => VetCustomerMapper.ToDto(c, reveal: false)).ToList(), page, size, total);
    }
}

/// <summary>Müşteri ayrıntısı (telefon açık; yalnızca sahibi veteriner; başkasının müşterisi 404).</summary>
[RequirePermission(Perm.Vet.CustomersManage, Perm.Vet.RecordsManage)]
public sealed record GetVetCustomerQuery(Guid Id) : IQuery<VetCustomerDto>;

internal sealed class GetVetCustomerHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<GetVetCustomerQuery, VetCustomerDto>
{
    public async Task<VetCustomerDto> Handle(GetVetCustomerQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var c = await db.VetCustomers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.Id && x.VetUserId == me, ct) ?? throw VetAccess.NotFound("Müşteri");
        return VetCustomerMapper.ToDto(c, reveal: true);
    }
}

// =====================================================================================================
// Fiyat listesi (her veteriner kendi kalemlerini tutar; fiyat sürümleri yalnızca eklenir)
// =====================================================================================================

/// <param name="CurrentPrice">Şu an geçerli birim fiyat (yeni işlemlerde varsayılan olur; eski işlemler kendi snapshot'ını korur).</param>
public sealed record VetPriceItemDto(Guid Id, string Name, VetItemKind Kind, VetUnit Unit, bool IsActive, decimal? CurrentPrice, DateTimeOffset? PriceValidFrom, DateTimeOffset CreatedAt);

public sealed record VetPriceVersionDto(Guid Id, decimal Price, DateTimeOffset ValidFrom, DateTimeOffset CreatedAt);

internal static class VetPriceMapper
{
    public static bool UnitMatchesKind(VetItemKind kind, VetUnit unit) => kind == VetItemKind.Service ? unit == VetUnit.Service : unit != VetUnit.Service;

    public static async Task<VetPriceItem> LoadMine(AppDbContext db, Guid me, Guid id, CancellationToken ct) =>
        await db.VetPriceItems.FirstOrDefaultAsync(i => i.Id == id && i.VetUserId == me, ct) ?? throw VetAccess.NotFound("Fiyat kalemi");

    /// <summary>Kalemlerin verilen andaki geçerli fiyatı (sürümü olmayanlar yok).</summary>
    public static async Task<Dictionary<Guid, (decimal Price, DateTimeOffset ValidFrom)>> CurrentPrices(AppDbContext db, IReadOnlyCollection<Guid> itemIds, DateTimeOffset at, CancellationToken ct)
    {
        if (itemIds.Count == 0) return new();
        var versions = await db.VetPriceVersions.AsNoTracking().Where(v => itemIds.Contains(v.PriceItemId) && v.ValidFrom <= at)
            .Select(v => new { v.Id, v.PriceItemId, v.Price, v.ValidFrom }).ToListAsync(ct);
        return versions.GroupBy(v => v.PriceItemId).ToDictionary(g => g.Key, g =>
        {
            var last = g.OrderByDescending(v => v.ValidFrom).ThenByDescending(v => v.Id).First();
            return (last.Price, last.ValidFrom);
        });
    }

    public static VetPriceItemDto ToDto(VetPriceItem i, Dictionary<Guid, (decimal Price, DateTimeOffset ValidFrom)> prices) =>
        new(i.Id, i.Name, i.Kind, i.Unit, i.IsActive, prices.TryGetValue(i.Id, out var p) ? p.Price : null, prices.TryGetValue(i.Id, out var p2) ? p2.ValidFrom : null, i.CreatedAt);

    public static void PriceRules<T>(IRuleBuilder<T, decimal> rule) =>
        rule.GreaterThanOrEqualTo(0m).LessThanOrEqualTo(VetLimits.MaxUnitPrice)
            .Must(p => VetCalculator.HasAtMostDecimals(p, VetLimits.UnitPriceDecimals)).WithMessage($"Birim fiyat en fazla {VetLimits.UnitPriceDecimals} ondalık basamaklı olabilir.");
}

[RequirePermission(Perm.Vet.PricesManage, Perm.Vet.RecordsManage)]
public sealed record ListVetPriceItemsQuery(VetItemKind? Kind, bool IncludeInactive, string? Search) : IQuery<IReadOnlyList<VetPriceItemDto>>;

internal sealed class ListVetPriceItemsHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : IQueryHandler<ListVetPriceItemsQuery, IReadOnlyList<VetPriceItemDto>>
{
    public async Task<IReadOnlyList<VetPriceItemDto>> Handle(ListVetPriceItemsQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var query = db.VetPriceItems.AsNoTracking().Where(i => i.VetUserId == me);
        if (q.Kind is { } k) query = query.Where(i => i.Kind == k);
        if (!q.IncludeInactive) query = query.Where(i => i.IsActive);
        if (!string.IsNullOrWhiteSpace(q.Search)) { var p = Paging.LikePattern(q.Search); query = query.Where(i => EF.Functions.ILike(i.Name, p)); }
        var items = await query.OrderBy(i => i.Kind).ThenBy(i => i.Name).Take(500).ToListAsync(ct);
        var prices = await VetPriceMapper.CurrentPrices(db, items.Select(i => i.Id).ToList(), time.GetUtcNow(), ct);
        return items.Select(i => VetPriceMapper.ToDto(i, prices)).ToList();
    }
}

/// <summary>Fiyat kalemi + ilk fiyat. Tür ve birim sonradan değişmez (hizmet: "Hizmet" birimi; ilaç: paket/doz/ml/adet/gram).</summary>
[RequirePermission(Perm.Vet.PricesManage)]
public sealed record CreateVetPriceItemCommand(string Name, VetItemKind Kind, VetUnit Unit, decimal Price) : ICommand<VetPriceItemDto>;

internal sealed class CreateVetPriceItemValidator : AbstractValidator<CreateVetPriceItemCommand>
{
    public CreateVetPriceItemValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Ad gerekli.").MaximumLength(100);
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.Unit).IsInEnum();
        RuleFor(x => x).Must(x => VetPriceMapper.UnitMatchesKind(x.Kind, x.Unit)).WithMessage("Hizmet için birim 'Hizmet', ilaç için paket/doz/ml/adet/gram olmalıdır.").OverridePropertyName("unit");
        VetPriceMapper.PriceRules(RuleFor(x => x.Price));
    }
}

internal sealed class CreateVetPriceItemHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<CreateVetPriceItemCommand, VetPriceItemDto>
{
    public async Task<VetPriceItemDto> Handle(CreateVetPriceItemCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var name = c.Name.Trim();
        if (await db.VetPriceItems.AnyAsync(i => i.VetUserId == me && i.Kind == c.Kind && i.Name.ToLower() == name.ToLower(), ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Aynı türde aynı adlı bir kalem zaten var.", StatusCodes.Status409Conflict);
        var now = time.GetUtcNow();
        var item = new VetPriceItem { Id = Guid.CreateVersion7(), VetUserId = me, Name = name, Kind = c.Kind, Unit = c.Unit, IsActive = true, CreatedAt = now };
        db.VetPriceItems.Add(item);
        db.VetPriceVersions.Add(new VetPriceVersion { Id = Guid.CreateVersion7(), PriceItemId = item.Id, Price = c.Price, ValidFrom = now, CreatedByUserId = me, CreatedAt = now });
        await db.SaveChangesAsync(ct);
        return VetPriceMapper.ToDto(item, new() { [item.Id] = (c.Price, now) });
    }
}

[RequirePermission(Perm.Vet.PricesManage)]
public sealed record UpdateVetPriceItemCommand(Guid Id, string Name, bool IsActive) : ICommand<VetPriceItemDto>;

internal sealed class UpdateVetPriceItemValidator : AbstractValidator<UpdateVetPriceItemCommand>
{
    public UpdateVetPriceItemValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().WithMessage("Ad gerekli.").MaximumLength(100);
    }
}

internal sealed class UpdateVetPriceItemHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<UpdateVetPriceItemCommand, VetPriceItemDto>
{
    public async Task<VetPriceItemDto> Handle(UpdateVetPriceItemCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var item = await VetPriceMapper.LoadMine(db, me, c.Id, ct);
        var name = c.Name.Trim();
        if (!string.Equals(name, item.Name, StringComparison.CurrentCultureIgnoreCase)
            && await db.VetPriceItems.AnyAsync(i => i.VetUserId == me && i.Kind == item.Kind && i.Id != item.Id && i.Name.ToLower() == name.ToLower(), ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Aynı türde aynı adlı bir kalem zaten var.", StatusCodes.Status409Conflict);
        item.Name = name; item.IsActive = c.IsActive;
        await db.SaveChangesAsync(ct);
        return VetPriceMapper.ToDto(item, await VetPriceMapper.CurrentPrices(db, [item.Id], time.GetUtcNow(), ct));
    }
}

/// <summary>
/// Yeni fiyat: eski satırın üzerine yazılmaz, yeni sürüm eklenir (şu andan itibaren geçerli). Yalnızca gelecekteki işlemleri etkiler;
/// mevcut işlemler kendi fiyat snapshot'ını korur. Aynı fiyat tekrar girilirse yeni sürüm eklenmez.
/// </summary>
[RequirePermission(Perm.Vet.PricesManage)]
public sealed record SetVetPriceCommand(Guid ItemId, decimal Price) : ICommand<VetPriceItemDto>;

internal sealed class SetVetPriceValidator : AbstractValidator<SetVetPriceCommand>
{
    public SetVetPriceValidator()
    {
        RuleFor(x => x.ItemId).NotEmpty();
        VetPriceMapper.PriceRules(RuleFor(x => x.Price));
    }
}

internal sealed class SetVetPriceHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<SetVetPriceCommand, VetPriceItemDto>
{
    public async Task<VetPriceItemDto> Handle(SetVetPriceCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var item = await VetPriceMapper.LoadMine(db, me, c.ItemId, ct);
        var now = time.GetUtcNow();
        var current = (await VetPriceMapper.CurrentPrices(db, [item.Id], now, ct)).GetValueOrDefault(item.Id);
        if (current.ValidFrom != default && current.Price == c.Price) return VetPriceMapper.ToDto(item, new() { [item.Id] = current });
        db.VetPriceVersions.Add(new VetPriceVersion { Id = Guid.CreateVersion7(), PriceItemId = item.Id, Price = c.Price, ValidFrom = now, CreatedByUserId = me, CreatedAt = now });
        await db.SaveChangesAsync(ct);
        return VetPriceMapper.ToDto(item, new() { [item.Id] = (c.Price, now) });
    }
}

/// <summary>Kalemin fiyat geçmişi (en yeni önce).</summary>
[RequirePermission(Perm.Vet.PricesManage, Perm.Vet.RecordsManage)]
public sealed record GetVetPriceHistoryQuery(Guid ItemId) : IQuery<IReadOnlyList<VetPriceVersionDto>>;

internal sealed class GetVetPriceHistoryHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<GetVetPriceHistoryQuery, IReadOnlyList<VetPriceVersionDto>>
{
    public async Task<IReadOnlyList<VetPriceVersionDto>> Handle(GetVetPriceHistoryQuery q, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        if (!await db.VetPriceItems.AsNoTracking().AnyAsync(i => i.Id == q.ItemId && i.VetUserId == me, ct)) throw VetAccess.NotFound("Fiyat kalemi");
        var rows = await db.VetPriceVersions.AsNoTracking().Where(v => v.PriceItemId == q.ItemId).OrderByDescending(v => v.ValidFrom).ThenByDescending(v => v.Id).ToListAsync(ct);
        return rows.Select(v => new VetPriceVersionDto(v.Id, v.Price, v.ValidFrom, v.CreatedAt)).ToList();
    }
}
