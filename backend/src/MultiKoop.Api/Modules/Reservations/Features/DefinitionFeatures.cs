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
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Prices.Domain;
using MultiKoop.Api.Modules.Reservations.Domain;

namespace MultiKoop.Api.Modules.Reservations.Features;

internal static class ReservationDefinitions
{
    public const string WaterPriceCode = "water";

    /// <summary>Ortak su fiyat kalemi (saat; kaynak "Water"): yoksa oluşturur. SaveChanges çağırmaz.</summary>
    public static async Task<PriceItem> EnsureWaterItem(AppDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var local = db.PriceItems.Local.FirstOrDefault(i => i.Code == WaterPriceCode);
        if (local is not null) return local;
        var item = await db.PriceItems.FirstOrDefaultAsync(i => i.Code == WaterPriceCode, ct);
        if (item is not null) return item;
        item = new PriceItem { Id = Guid.CreateVersion7(), Code = WaterPriceCode, Name = "Su (saat)", Unit = LedgerUnit.Hour, Module = LedgerSources.Water, CreatedAt = now };
        db.PriceItems.Add(item);
        return item;
    }

    public static async Task<Dictionary<Guid, decimal?>> CurrentPrices(AppDbContext db, IReadOnlyCollection<Guid> itemIds, DateTimeOffset now, CancellationToken ct)
    {
        var versions = await db.PriceVersions.AsNoTracking().Where(v => v.VoidedAt == null && v.ValidFrom <= now && itemIds.Contains(v.PriceItemId))
            .Select(v => new { v.PriceItemId, v.ValidFrom, v.Price }).ToListAsync(ct);
        return itemIds.ToDictionary(id => id, id => versions.Where(v => v.PriceItemId == id).OrderByDescending(v => v.ValidFrom).Select(v => (decimal?)v.Price).FirstOrDefault());
    }

    /// <param name="personnel">Personel iç notunu (Note) görebilir; çiftçiye dönmez.</param>
    public static async Task<List<ReservationResourceDto>> ToDtos(AppDbContext db, IReadOnlyList<ReservationResource> rows, ReservationSettingsValues settings, DateTimeOffset now, bool personnel, CancellationToken ct)
    {
        var poolIds = rows.Where(r => r.PoolId != null).Select(r => r.PoolId!.Value).Distinct().ToList();
        var pools = await db.WaterPools.AsNoTracking().Where(p => poolIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var prices = await CurrentPrices(db, rows.Select(r => r.PriceItemId).Distinct().ToList(), now, ct);
        return rows.Select(r =>
        {
            var limits = ReservationRules.LimitsFor(r.Kind, settings, r.MaxHours, r.MinGapHours);
            var pool = r.PoolId is { } pid ? pools.GetValueOrDefault(pid) : null;
            return new ReservationResourceDto(r.Id, r.Kind, r.Name, r.IsActive && (pool?.IsActive ?? true), r.PoolId, pool?.Name, pool?.WaterStatus,
                limits.MaxHours, limits.MinGapHours, prices.GetValueOrDefault(r.PriceItemId), personnel ? r.Note : null);
        }).ToList();
    }
}

// ---- Havuzlar ----
[RequirePermission(Perm.Water.Approve, Perm.Water.Request, Perm.Water.RequestOwn, Perm.Reservations.RulesManage)]
public sealed record ListWaterPoolsQuery(bool IncludeInactive = false) : IQuery<IReadOnlyList<WaterPoolDto>>;

internal sealed class ListWaterPoolsHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<ListWaterPoolsQuery, IReadOnlyList<WaterPoolDto>>
{
    public async Task<IReadOnlyList<WaterPoolDto>> Handle(ListWaterPoolsQuery q, CancellationToken ct)
    {
        var includeInactive = q.IncludeInactive && user.HasAnyPermission(Perm.Reservations.RulesManage, Perm.Water.Approve);
        var pools = await db.WaterPools.AsNoTracking().Where(p => includeInactive || p.IsActive).OrderBy(p => p.Name).ToListAsync(ct);
        // Durumu kimin değiştirdiği ve not yalnızca personele (sucu/talep alan/yönetim kurulu); çiftçi yalnızca durumu görür.
        return await Map(db, pools, user.HasAnyPermission(Perm.Water.Request, Perm.Water.Approve, Perm.Reservations.RulesManage), ct);
    }

    public static async Task<List<WaterPoolDto>> Map(AppDbContext db, IReadOnlyList<WaterPool> pools, bool staff, CancellationToken ct)
    {
        var ids = pools.Select(p => p.Id).ToList();
        var counts = await db.ReservationResources.AsNoTracking().Where(r => r.PoolId != null && ids.Contains(r.PoolId.Value) && r.IsActive)
            .GroupBy(r => r.PoolId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var uIds = pools.Where(p => p.StatusChangedByUserId != null).Select(p => p.StatusChangedByUserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        return pools.Select(p => new WaterPoolDto(p.Id, p.Name, p.IsActive, p.WaterStatus, p.StatusChangedAt,
            staff && p.StatusChangedByUserId is { } u ? names.GetValueOrDefault(u) : null, staff ? p.StatusNote : null, counts.GetValueOrDefault(p.Id))).ToList();
    }
}

/// <summary>Havuz tanımlar (yönetim kurulu: <c>Reservations.Rules.Manage</c>). Silinmez, pasifleştirilir. Yeni havuzda su durumu "Yeterli" başlar.</summary>
[RequirePermission(Perm.Reservations.RulesManage)]
public sealed record CreateWaterPoolCommand(string Name) : ICommand<WaterPoolDto>;

internal sealed class CreateWaterPoolValidator : AbstractValidator<CreateWaterPoolCommand>
{
    public CreateWaterPoolValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
}

internal sealed class CreateWaterPoolHandler(AppDbContext db, TimeProvider time) : ICommandHandler<CreateWaterPoolCommand, WaterPoolDto>
{
    public async Task<WaterPoolDto> Handle(CreateWaterPoolCommand c, CancellationToken ct)
    {
        var name = c.Name.Trim();
        if (await db.WaterPools.AnyAsync(p => p.Name == name, ct)) throw new ApiException(ApiErrorCodes.Conflict, "Aynı adlı bir havuz zaten var.", StatusCodes.Status409Conflict);
        var pool = new WaterPool { Id = Guid.CreateVersion7(), Name = name, CreatedAt = time.GetUtcNow() };
        db.WaterPools.Add(pool);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return (await ListWaterPoolsHandler.Map(db, [pool], true, ct))[0];
    }
}

[RequirePermission(Perm.Reservations.RulesManage)]
public sealed record UpdateWaterPoolCommand(Guid PoolId, string Name, bool IsActive) : ICommand<WaterPoolDto>;

internal sealed class UpdateWaterPoolValidator : AbstractValidator<UpdateWaterPoolCommand>
{
    public UpdateWaterPoolValidator()
    {
        RuleFor(x => x.PoolId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
    }
}

internal sealed class UpdateWaterPoolHandler(AppDbContext db) : ICommandHandler<UpdateWaterPoolCommand, WaterPoolDto>
{
    public async Task<WaterPoolDto> Handle(UpdateWaterPoolCommand c, CancellationToken ct)
    {
        var pool = await db.WaterPools.FirstOrDefaultAsync(p => p.Id == c.PoolId, ct) ?? throw new ApiException(ApiErrorCodes.NotFound, "Havuz bulunamadı.", StatusCodes.Status404NotFound);
        var name = c.Name.Trim();
        if (await db.WaterPools.AnyAsync(p => p.Name == name && p.Id != pool.Id, ct)) throw new ApiException(ApiErrorCodes.Conflict, "Aynı adlı bir havuz zaten var.", StatusCodes.Status409Conflict);
        pool.Name = name;
        pool.IsActive = c.IsActive;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return (await ListWaterPoolsHandler.Map(db, [pool], true, ct))[0];
    }
}

/// <summary>
/// Havuz su durumunu girer (sucu: <c>Water.Approve</c>): Yeterli / Az / Yok; kim, ne zaman, not geçmişe yazılır. "Yok" iken o havuzun kuyularına yeni talep ve onay
/// 409 <c>water_unavailable</c> olur; önceden onaylı rezervasyonlar kendiliğinden iptal olmaz (etkilenenler ayrıca listelenir).
/// </summary>
[RequirePermission(Perm.Water.Approve)]
public sealed record SetPoolWaterStatusCommand(Guid PoolId, PoolWaterStatus Status, string? Note) : ICommand<WaterPoolDto>;

internal sealed class SetPoolWaterStatusValidator : AbstractValidator<SetPoolWaterStatusCommand>
{
    public SetPoolWaterStatusValidator()
    {
        RuleFor(x => x.PoolId).NotEmpty();
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

internal sealed class SetPoolWaterStatusHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<SetPoolWaterStatusCommand, WaterPoolDto>
{
    public async Task<WaterPoolDto> Handle(SetPoolWaterStatusCommand c, CancellationToken ct)
    {
        var pool = await db.WaterPools.FirstOrDefaultAsync(p => p.Id == c.PoolId, ct) ?? throw new ApiException(ApiErrorCodes.NotFound, "Havuz bulunamadı.", StatusCodes.Status404NotFound);
        var now = time.GetUtcNow();
        var note = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim();
        pool.WaterStatus = c.Status;
        pool.StatusChangedAt = now;
        pool.StatusChangedByUserId = user.UserId;
        pool.StatusNote = note;
        db.PoolStatusChanges.Add(new PoolStatusChange { Id = Guid.CreateVersion7(), PoolId = pool.Id, Status = c.Status, Note = note, ChangedByUserId = user.UserId!.Value, ChangedAt = now });
        await db.SaveChangesAsync(ct);
        return (await ListWaterPoolsHandler.Map(db, [pool], true, ct))[0];
    }
}

[RequirePermission(Perm.Water.Approve, Perm.Reservations.RulesManage)]
public sealed record ListPoolStatusHistoryQuery(Guid PoolId, int Page = 1, int PageSize = 50) : IQuery<PagedResult<PoolStatusChangeDto>>;

internal sealed class ListPoolStatusHistoryHandler(AppDbContext db) : IQueryHandler<ListPoolStatusHistoryQuery, PagedResult<PoolStatusChangeDto>>
{
    public async Task<PagedResult<PoolStatusChangeDto>> Handle(ListPoolStatusHistoryQuery q, CancellationToken ct)
    {
        if (!await db.WaterPools.AnyAsync(p => p.Id == q.PoolId, ct)) throw new ApiException(ApiErrorCodes.NotFound, "Havuz bulunamadı.", StatusCodes.Status404NotFound);
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var query = db.PoolStatusChanges.AsNoTracking().Where(c => c.PoolId == q.PoolId);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(c => c.ChangedAt).ThenByDescending(c => c.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var uIds = rows.Select(r => r.ChangedByUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        return new PagedResult<PoolStatusChangeDto>(rows.Select(r => new PoolStatusChangeDto(r.Id, r.Status, r.Note, names.GetValueOrDefault(r.ChangedByUserId), r.ChangedAt)).ToList(), page, size, total);
    }
}

/// <summary>
/// Havuzda su "Yok" iken (ya da genel olarak) o havuzun kuyularındaki, henüz bitmemiş Beklemede/Onaylı rezervasyonları listeler (sucu bunları arayıp bilgilendirir;
/// sistem bunları kendiliğinden iptal etmez).
/// </summary>
[RequirePermission(Perm.Water.Approve)]
public sealed record ListAffectedReservationsQuery(Guid PoolId) : IQuery<IReadOnlyList<ReservationDto>>;

internal sealed class ListAffectedReservationsHandler(AppDbContext db, ICurrentUser user, IOptions<ReservationOptions> options, TimeProvider time)
    : IQueryHandler<ListAffectedReservationsQuery, IReadOnlyList<ReservationDto>>
{
    public async Task<IReadOnlyList<ReservationDto>> Handle(ListAffectedReservationsQuery q, CancellationToken ct)
    {
        if (!await db.WaterPools.AnyAsync(p => p.Id == q.PoolId, ct)) throw new ApiException(ApiErrorCodes.NotFound, "Havuz bulunamadı.", StatusCodes.Status404NotFound);
        var now = time.GetUtcNow();
        var rows = await db.Reservations.AsNoTracking()
            .Where(r => db.ReservationResources.Any(x => x.Id == r.ResourceId && x.PoolId == q.PoolId) && r.EndAt > now
                && (r.Status == ReservationStatus.Approved || (r.Status == ReservationStatus.Pending && r.StartAt > now)))
            .OrderBy(r => r.StartAt).ThenBy(r => r.Id).Take(500).ToListAsync(ct);
        return await ReservationAccess.ToDtos(db, user, rows, await ReservationAccess.LoadSettings(db, options, ct), now, ct);
    }
}

// ---- Kaynaklar (kuyu / makine) ----
/// <summary>
/// Kuyu/makine listesi. Çiftçi için: havuz durumu, geçerli saat ücreti ve sınırlar dahil; yalnızca aktif olanlar. Tanım yöneticisi ve onaylayanlar
/// <c>includeInactive</c> ile pasifleri de görür. Kullanıcı yalnızca izni olduğu türleri görür (su izni olan kuyuları, makine izni olan makineleri).
/// </summary>
[RequirePermission(Perm.Water.RequestOwn, Perm.Water.Request, Perm.Water.Approve, Perm.Machine.RequestOwn, Perm.Machine.Request, Perm.Machine.Approve, Perm.Reservations.RulesManage)]
public sealed record ListReservationResourcesQuery(ResourceKind? Kind, bool IncludeInactive = false) : IQuery<IReadOnlyList<ReservationResourceDto>>;

internal sealed class ListReservationResourcesHandler(AppDbContext db, ICurrentUser user, IOptions<ReservationOptions> options, TimeProvider time)
    : IQueryHandler<ListReservationResourcesQuery, IReadOnlyList<ReservationResourceDto>>
{
    public async Task<IReadOnlyList<ReservationResourceDto>> Handle(ListReservationResourcesQuery q, CancellationToken ct)
    {
        var kinds = new[] { ResourceKind.Well, ResourceKind.Machine }.Where(k => ReservationAccess.CanUseKind(user, k) && (q.Kind is null || q.Kind == k)).ToList();
        var includeInactive = q.IncludeInactive && (user.HasPermission(Perm.Reservations.RulesManage) || kinds.Any(k => ReservationAccess.CanApprove(user, k)));
        var rows = await db.ReservationResources.AsNoTracking().Where(r => kinds.Contains(r.Kind) && (includeInactive || r.IsActive)).OrderBy(r => r.Kind).ThenBy(r => r.Name).ToListAsync(ct);
        var dtos = await ReservationDefinitions.ToDtos(db, rows, await ReservationAccess.LoadSettings(db, options, ct), time.GetUtcNow(), ReservationAccess.IsPersonnel(user), ct);
        return includeInactive ? dtos : dtos.Where(d => d.IsActive).ToList();
    }
}

/// <summary>
/// Kuyu ya da makine tanımlar (yönetim kurulu). Kuyu bir havuza bağlıdır ve ortak "water" saat ücretini kullanır; makineye kendi fiyat kalemi (saat) açılır
/// (fiyatı muhasebe girer). Makine için üst sınır / iki iş arası süre isteğe bağlıdır (boşsa sınır yok); su sınırları ayarlardadır.
/// </summary>
[RequirePermission(Perm.Reservations.RulesManage)]
public sealed record CreateReservationResourceCommand(ResourceKind Kind, string Name, Guid? PoolId, decimal? MaxHours, int? MinGapHours, string? Note) : ICommand<ReservationResourceDto>;

internal sealed class CreateReservationResourceValidator : AbstractValidator<CreateReservationResourceCommand>
{
    public CreateReservationResourceValidator()
    {
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(ReservationNotificationText.SmsNameMax); // SMS'e sığsın
        RuleFor(x => x.Note).MaximumLength(300);
        RuleFor(x => x).Must(x => x.Kind != ResourceKind.Well || x.PoolId is not null).WithMessage("Kuyu için havuz seçilmelidir.").OverridePropertyName("PoolId");
        RuleFor(x => x).Must(x => x.Kind != ResourceKind.Machine || x.PoolId is null).WithMessage("Makineye havuz bağlanmaz.").OverridePropertyName("PoolId");
        RuleFor(x => x).Must(x => x.Kind == ResourceKind.Machine || (x.MaxHours is null && x.MinGapHours is null))
            .WithMessage("Kuyu sınırları kooperatif ayarlarından belirlenir; kuyuya özel sınır verilemez.").OverridePropertyName("MaxHours");
        RuleFor(x => x).Must(x => ReservationRules.ValidateMachineLimits(x.MaxHours, x.MinGapHours) is null)
            .WithMessage(x => ReservationRules.ValidateMachineLimits(x.MaxHours, x.MinGapHours) ?? "").OverridePropertyName("MaxHours");
    }
}

internal sealed class CreateReservationResourceHandler(AppDbContext db, IOptions<ReservationOptions> options, TimeProvider time) : ICommandHandler<CreateReservationResourceCommand, ReservationResourceDto>
{
    public async Task<ReservationResourceDto> Handle(CreateReservationResourceCommand c, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var name = c.Name.Trim();
        if (await db.ReservationResources.AnyAsync(r => r.Kind == c.Kind && r.Name == name, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu türde aynı adlı bir kaynak zaten var.", StatusCodes.Status409Conflict);
        if (c.Kind == ResourceKind.Well && !await db.WaterPools.AnyAsync(p => p.Id == c.PoolId, ct))
            throw new ApiException(ApiErrorCodes.NotFound, "Havuz bulunamadı.", StatusCodes.Status404NotFound);

        PriceItem item;
        if (c.Kind == ResourceKind.Well) item = await ReservationDefinitions.EnsureWaterItem(db, now, ct);
        else
        {
            var id = Guid.CreateVersion7();
            item = new PriceItem { Id = Guid.CreateVersion7(), Code = $"machine-{id:N}", Name = $"Makine: {name}", Unit = LedgerUnit.Hour, Module = LedgerSources.Machine, CreatedAt = now };
            db.PriceItems.Add(item);
        }
        var resource = new ReservationResource
        {
            Id = Guid.CreateVersion7(), Kind = c.Kind, Name = name, PoolId = c.Kind == ResourceKind.Well ? c.PoolId : null,
            MaxHours = c.Kind == ResourceKind.Machine ? c.MaxHours : null, MinGapHours = c.Kind == ResourceKind.Machine ? c.MinGapHours : null,
            PriceItemId = item.Id, Note = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim(), CreatedAt = now,
        };
        db.ReservationResources.Add(resource);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return (await ReservationDefinitions.ToDtos(db, [resource], await ReservationAccess.LoadSettings(db, options, ct), now, true, ct))[0];
    }
}

/// <summary>Kuyu/makine düzenler ve pasifleştirir (türü değişmez; silinmez). Pasif kaynağa yeni talep alınmaz; mevcut rezervasyonlar etkilenmez.</summary>
[RequirePermission(Perm.Reservations.RulesManage)]
public sealed record UpdateReservationResourceCommand(Guid ResourceId, string Name, bool IsActive, Guid? PoolId, decimal? MaxHours, int? MinGapHours, string? Note) : ICommand<ReservationResourceDto>;

internal sealed class UpdateReservationResourceValidator : AbstractValidator<UpdateReservationResourceCommand>
{
    public UpdateReservationResourceValidator()
    {
        RuleFor(x => x.ResourceId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(ReservationNotificationText.SmsNameMax);
        RuleFor(x => x.Note).MaximumLength(300);
        RuleFor(x => x).Must(x => ReservationRules.ValidateMachineLimits(x.MaxHours, x.MinGapHours) is null)
            .WithMessage(x => ReservationRules.ValidateMachineLimits(x.MaxHours, x.MinGapHours) ?? "").OverridePropertyName("MaxHours");
    }
}

internal sealed class UpdateReservationResourceHandler(AppDbContext db, IOptions<ReservationOptions> options, TimeProvider time) : ICommandHandler<UpdateReservationResourceCommand, ReservationResourceDto>
{
    public async Task<ReservationResourceDto> Handle(UpdateReservationResourceCommand c, CancellationToken ct)
    {
        var r = await db.ReservationResources.FirstOrDefaultAsync(x => x.Id == c.ResourceId, ct) ?? throw ReservationAccess.ResourceNotFound();
        var name = c.Name.Trim();
        if (await db.ReservationResources.AnyAsync(x => x.Kind == r.Kind && x.Name == name && x.Id != r.Id, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu türde aynı adlı bir kaynak zaten var.", StatusCodes.Status409Conflict);
        if (r.Kind == ResourceKind.Well)
        {
            if (c.MaxHours is not null || c.MinGapHours is not null)
                throw new ApiException(ApiErrorCodes.BadRequest, "Kuyu sınırları kooperatif ayarlarından belirlenir; kuyuya özel sınır verilemez.");
            var poolId = c.PoolId ?? r.PoolId;
            if (!await db.WaterPools.AnyAsync(p => p.Id == poolId, ct)) throw new ApiException(ApiErrorCodes.NotFound, "Havuz bulunamadı.", StatusCodes.Status404NotFound);
            r.PoolId = poolId;
        }
        else
        {
            if (c.PoolId is not null) throw new ApiException(ApiErrorCodes.BadRequest, "Makineye havuz bağlanmaz.");
            r.MaxHours = c.MaxHours;
            r.MinGapHours = c.MinGapHours;
            var item = await db.PriceItems.FirstAsync(i => i.Id == r.PriceItemId, ct);
            item.Name = $"Makine: {name}";
        }
        r.Name = name;
        r.IsActive = c.IsActive;
        r.Note = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim();
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return (await ReservationDefinitions.ToDtos(db, [r], await ReservationAccess.LoadSettings(db, options, ct), time.GetUtcNow(), true, ct))[0];
    }
}

// ---- Ayarlar ----
[RequirePermission(Perm.Water.RequestOwn, Perm.Water.Request, Perm.Water.Approve, Perm.Machine.RequestOwn, Perm.Machine.Request, Perm.Machine.Approve, Perm.Reservations.RulesManage)]
public sealed record GetReservationSettingsQuery : IQuery<ReservationSettingsDto>;

internal sealed class GetReservationSettingsHandler(AppDbContext db, IOptions<ReservationOptions> options) : IQueryHandler<GetReservationSettingsQuery, ReservationSettingsDto>
{
    public async Task<ReservationSettingsDto> Handle(GetReservationSettingsQuery q, CancellationToken ct)
    {
        var v = await ReservationAccess.LoadSettings(db, options, ct);
        var updated = await db.ReservationSettings.AsNoTracking().Select(s => (DateTimeOffset?)s.UpdatedAt).FirstOrDefaultAsync(ct);
        return new ReservationSettingsDto(v.WaterMaxHours, v.WaterMinGapHours, v.HorizonDays, v.FarmerCancelHoursBefore, v.MachineMaxOpenRequests, updated);
    }
}

/// <summary>
/// Su sınırlarını ve rezervasyon penceresini belirler (yönetim kurulu): tek seferlik üst sınır (saat), aynı hane + aynı kuyuda iki rezervasyon arası en az süre (saat; 10 gün = 240),
/// en fazla kaç gün ileri rezervasyon, çiftçinin onaylı rezervasyonunu gerekçesiz iptal edebileceği son süre (başlangıca kaç saat kala). Yalnızca sonraki kararları etkiler.
/// </summary>
[RequirePermission(Perm.Reservations.RulesManage)]
public sealed record SetReservationSettingsCommand(decimal WaterMaxHours, int WaterMinGapHours, int HorizonDays, int FarmerCancelHoursBefore, int? MachineMaxOpenRequests = null) : ICommand<ReservationSettingsDto>;

internal sealed class SetReservationSettingsValidator : AbstractValidator<SetReservationSettingsCommand>
{
    public SetReservationSettingsValidator() =>
        RuleFor(x => x).Must(x => ReservationRules.ValidateSettings(x.WaterMaxHours, x.WaterMinGapHours, x.HorizonDays, x.FarmerCancelHoursBefore, x.MachineMaxOpenRequests ?? 2) is null)
            .WithMessage(x => ReservationRules.ValidateSettings(x.WaterMaxHours, x.WaterMinGapHours, x.HorizonDays, x.FarmerCancelHoursBefore, x.MachineMaxOpenRequests ?? 2) ?? "").OverridePropertyName("Ayarlar");
}

internal sealed class SetReservationSettingsHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<SetReservationSettingsCommand, ReservationSettingsDto>
{
    public async Task<ReservationSettingsDto> Handle(SetReservationSettingsCommand c, CancellationToken ct)
    {
        var s = await db.ReservationSettings.FirstOrDefaultAsync(ct);
        if (s is null) { s = new ReservationSettings(); db.ReservationSettings.Add(s); }
        s.WaterMaxHours = c.WaterMaxHours;
        s.WaterMinGapHours = c.WaterMinGapHours;
        s.HorizonDays = c.HorizonDays;
        s.FarmerCancelHoursBefore = c.FarmerCancelHoursBefore;
        if (c.MachineMaxOpenRequests is { } open) s.MachineMaxOpenRequests = open; // verilmezse mevcut değer korunur (eski istemciler)
        s.UpdatedAt = time.GetUtcNow();
        s.UpdatedByUserId = user.UserId;
        await db.SaveChangesAsync(ct); // tek satır migration ile açılır; yoksa eklenir
        return new ReservationSettingsDto(c.WaterMaxHours, c.WaterMinGapHours, c.HorizonDays, c.FarmerCancelHoursBefore, s.MachineMaxOpenRequests, s.UpdatedAt);
    }
}
