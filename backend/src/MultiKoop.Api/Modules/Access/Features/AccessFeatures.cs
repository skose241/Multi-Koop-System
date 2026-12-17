using System.Text.Json;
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
using MultiKoop.Api.Modules.Access.Services;
using MultiKoop.Api.Modules.Auth.Features;
using MultiKoop.Api.Modules.Auth.Services;

namespace MultiKoop.Api.Modules.Access.Features;

/// <param name="IsFinancial">Mali rol: içinde en az bir mali izin var (içerikten hesaplanır; ad'dan değil).</param>
public sealed record RoleSummaryDto(Guid Id, string Name, bool IsSystem, bool ForbidsFinancialPermissions, bool IsFinancial);
public sealed record RoleDetailDto(Guid Id, string Name, bool IsSystem, bool ForbidsFinancialPermissions, bool IsFinancial, IReadOnlyList<string> Permissions);
public sealed record PermissionDto(string Code, string Name, string Group, bool IsFinancial, PermissionScope Scope);

/// <param name="Phone">Yalnızca kullanıcı yönetimi (Users.Manage) yetkisinde dolu; yalnızca mali rol yetkisi olanlara (YK) null gelir.</param>
public sealed record UserDto(
    Guid Id, Guid PersonId, string FullName, string MaskedNationalId, string? Phone, UserStatus Status,
    string? HouseholdMemberNo, IReadOnlyList<RoleSummaryDto> Roles);
public sealed record UserIdResult(Guid Id);
public sealed record RoleIdResult(Guid Id);
public sealed record MeDto(Guid UserId, string FullName, Guid? HouseholdId, IReadOnlyList<string> Permissions);

internal static class AccessErrors
{
    public static ApiException UserNotFound() => new(ApiErrorCodes.NotFound, "Kullanıcı bulunamadı.", StatusCodes.Status404NotFound);
    public static ApiException RoleNotFound() => new(ApiErrorCodes.NotFound, "Rol bulunamadı.", StatusCodes.Status404NotFound);
}

// ---- Ben kimim ----
[AuthenticatedOnly]
public sealed record GetMeQuery : IQuery<MeDto>;

internal sealed class GetMeHandler(ICurrentUser user) : IQueryHandler<GetMeQuery, MeDto>
{
    public Task<MeDto> Handle(GetMeQuery q, CancellationToken ct)
    {
        var a = user.Access!;
        return Task.FromResult(new MeDto(a.UserId, a.FullName, a.HouseholdId, a.Permissions.Order().ToList()));
    }
}

// ---- İzin kataloğu ve roller ----
// Yönetim kurulu (mali rol atama / mali izin düzenleme) bu iş için kullanıcıları (ad, maskeli TC, roller; telefon yok),
// rolleri ve izin kataloğunu görebilir. Başka bir ayrıcalık vermez.
[RequirePermission(Perm.Roles.Manage, Perm.Users.Manage, Perm.Users.FinancialRolesManage, Perm.Roles.FinancialPermissionsManage)]
public sealed record ListPermissionsQuery : IQuery<IReadOnlyList<PermissionDto>>;

internal sealed class ListPermissionsHandler : IQueryHandler<ListPermissionsQuery, IReadOnlyList<PermissionDto>>
{
    public Task<IReadOnlyList<PermissionDto>> Handle(ListPermissionsQuery q, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PermissionDto>>(PermissionCatalog.Definitions
            .Select(p => new PermissionDto(p.Code, p.Name, p.Group, p.IsFinancial, p.Scope)).ToList());
}

[RequirePermission(Perm.Roles.Manage, Perm.Users.Manage, Perm.Users.FinancialRolesManage, Perm.Roles.FinancialPermissionsManage)]
public sealed record ListRolesQuery : IQuery<IReadOnlyList<RoleDetailDto>>;

internal sealed class ListRolesHandler(AppDbContext db) : IQueryHandler<ListRolesQuery, IReadOnlyList<RoleDetailDto>>
{
    public async Task<IReadOnlyList<RoleDetailDto>> Handle(ListRolesQuery q, CancellationToken ct)
    {
        var roles = await db.Roles.AsNoTracking().Include(r => r.Permissions).OrderBy(r => r.Name).ToListAsync(ct);
        return roles.Select(r =>
        {
            var codes = r.Permissions.Select(p => p.PermissionCode).Where(PermissionCatalog.Exists).Order().ToList();
            return new RoleDetailDto(r.Id, r.Name, r.IsSystem, r.ForbidsFinancialPermissions, RoleRules.IsFinancialRole(codes), codes);
        }).ToList();
    }
}

/// <summary>
/// Rolün izin paketini TAMAMEN değiştirir. Mali olmayan izinlerin eklenmesi/çıkarılması <c>Roles.Manage</c> (sistem sahibi),
/// mali izinlerinki <c>Roles.FinancialPermissions.Manage</c> (yönetim kurulu) gerektirir. Sistem sahibi rolüne yalnızca belgedeki
/// SS sütunu izinleri eklenebilir ve kullanıcı/rol yönetimi izinleri çıkarılamaz; sistem sahibi rolüne sahip bir kullanıcının
/// kullandığı role mali izin eklenemez. Etkisi bir sonraki istekte görülür.
/// </summary>
[RequirePermission(Perm.Roles.Manage, Perm.Roles.FinancialPermissionsManage)]
public sealed record SetRolePermissionsCommand(Guid RoleId, IReadOnlyList<string> Permissions) : ICommand<RoleIdResult>;

public sealed class SetRolePermissionsValidator : AbstractValidator<SetRolePermissionsCommand>
{
    public SetRolePermissionsValidator() =>
        RuleFor(x => x.Permissions).NotNull().WithMessage("İzin listesi zorunludur.");
}

internal sealed class SetRolePermissionsHandler(
    AppDbContext db, RoleAdministration admin, ICurrentUser me, IAuditContext audit, IPermissionCache cache, IPostCommitActions postCommit)
    : ICommandHandler<SetRolePermissionsCommand, RoleIdResult>
{
    public async Task<RoleIdResult> Handle(SetRolePermissionsCommand c, CancellationToken ct)
    {
        await admin.Lock(ct);
        var role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == c.RoleId, ct)
            ?? throw AccessErrors.RoleNotFound();
        var wanted = c.Permissions.Distinct(StringComparer.Ordinal).ToList();
        // Katalogda olmayan (eski/ileri sürüm) kodlar listede gizli olduğundan istemci bunları göndermez; "tamamen değiştir" onları SİLMEZ (korunur).
        var old = role.Permissions.Select(p => p.PermissionCode).Where(PermissionCatalog.Exists).ToHashSet(StringComparer.Ordinal);
        var added = wanted.Where(w => !old.Contains(w)).Order(StringComparer.Ordinal).ToList();
        var removed = old.Where(o => !wanted.Contains(o)).Order(StringComparer.Ordinal).ToList();
        var wasFinancial = RoleRules.IsFinancialRole(old);
        var isFinancial = RoleRules.IsFinancialRole(wanted);

        audit.Details = new AuditDetails
        {
            Roles = [new AuditRoleRef(role.Id, role.Key, role.Name, isFinancial)],
            AddedPermissions = added, RemovedPermissions = removed,
            RoleWasFinancial = wasFinancial, RoleIsFinancial = isFinancial,
            Summary = isFinancial != wasFinancial
                ? (isFinancial ? "Rol paketi değişti; rol MALİ ROL oldu." : "Rol paketi değişti; rol artık mali rol değil.")
                : "Rol paketi değişti.",
        };

        RoleRules.EnsurePermissionsAllowed(role, wanted); // bilinmeyen kod, sistem sahibi beyaz listesi / mali izin yasağı

        // Yetki, değişen izinlerin türüne göre: mali olanlar yalnızca YK; mali olmayanlar Roles.Manage.
        var changed = added.Concat(removed).ToList();
        if (changed.Any(PermissionCatalog.IsFinancial) && !me.HasPermission(Perm.Roles.FinancialPermissionsManage))
            throw RoleAdministration.Forbidden("Rol paketlerinde mali izinleri yalnızca yönetim kurulu düzenleyebilir.");
        if (changed.Any(code => !PermissionCatalog.IsFinancial(code)) && !me.HasPermission(Perm.Roles.Manage))
            throw RoleAdministration.Forbidden("Rol paketlerinde mali olmayan izinleri düzenlemek için rol yönetimi yetkisi gerekir.");

        RoleRules.EnsureSystemOwnerCore(role, wanted);
        if (isFinancial && await admin.AnyHolderIsSystemOwner(role.Id, ct))
            throw new ApiException(ApiErrorCodes.Conflict,
                "Bu rolü kullanan kullanıcılar arasında sistem sahibi rolüne sahip olanlar var; role mali izin eklenemez.",
                StatusCodes.Status409Conflict);

        // Karar 9: SS'li bir kullanıcının taşıdığı role beyaz liste dışı (mali olmayan) izin de eklenemez.
        var outside = RoleRules.OutsideWhitelist(wanted);
        if (outside.Count > 0 && !RoleRules.IsSystemOwnerRole(role) && await admin.AnyHolderIsSystemOwner(role.Id, ct))
            throw new ApiException(ApiErrorCodes.Conflict,
                $"'{role.Name}' rolünü sistem sahibi rolüne sahip kullanıcılar da kullanıyor; sistem sahibi izin listesi dışındaki izinler eklenemez ({string.Join(", ", outside)}). " +
                "Önce bu rolü sistem sahibi kullanıcılardan kaldırın ya da bu izinleri ayrı bir rolde, sistem sahibi olmayan kullanıcılara verin.",
                StatusCodes.Status409Conflict);

        role.Permissions.RemoveAll(p => PermissionCatalog.Exists(p.PermissionCode) && !wanted.Contains(p.PermissionCode));
        foreach (var code in wanted.Where(w => role.Permissions.All(p => p.PermissionCode != w)))
            role.Permissions.Add(new RolePermission { RoleId = role.Id, PermissionCode = code });
        await db.SaveChangesAsync(ct);

        var roleId = role.Id;
        postCommit.Add(token => cache.InvalidateRole(roleId, token));
        return new RoleIdResult(role.Id);
    }
}

// ---- Kullanıcılar ----
[RequirePermission(Perm.Users.Manage, Perm.Users.FinancialRolesManage)]
public sealed record ListUsersQuery(string? Search, int Page = 1, int PageSize = 20) : IQuery<PagedResult<UserDto>>;

internal sealed class ListUsersHandler(AppDbContext db, INationalIdProtector protector, ICurrentUser me, RoleAdministration admin)
    : IQueryHandler<ListUsersQuery, PagedResult<UserDto>>
{
    public async Task<PagedResult<UserDto>> Handle(ListUsersQuery q, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = Paging.LikePattern(q.Search);
            query = query.Where(u => EF.Functions.ILike(u.Person.FullName, pattern));
        }
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var users = await query.Include(u => u.Person).OrderBy(u => u.Person.FullName).ThenBy(u => u.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);

        var userIds = users.Select(u => u.Id).ToList();
        var personIds = users.Select(u => u.PersonId).ToList();
        var roleRows = await db.UserRoles.AsNoTracking().Where(ur => userIds.Contains(ur.UserId))
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Id, r.Name, r.IsSystem, r.ForbidsFinancialPermissions })
            .ToListAsync(ct);
        var financial = await admin.FinancialRoleIds(roleRows.Select(r => r.Id).Distinct().ToList(), ct);
        var households = await db.HouseholdResponsibles.AsNoTracking().Where(r => personIds.Contains(r.PersonId) && r.ValidTo == null)
            .Join(db.Households, r => r.HouseholdId, h => h.Id, (r, h) => new { r.PersonId, h.MemberNo }).ToDictionaryAsync(x => x.PersonId, x => x.MemberNo, ct);

        var showPhone = me.HasPermission(Perm.Users.Manage); // yönetim kurulu görünümünde telefon yok
        var items = users.Select(u => new UserDto(u.Id, u.PersonId, u.Person.FullName,
            NationalId.Mask(protector.Decrypt(u.Person.NationalIdEncrypted)), showPhone ? u.Person.Phone : null, u.Status,
            households.GetValueOrDefault(u.PersonId),
            roleRows.Where(r => r.UserId == u.Id)
                .Select(r => new RoleSummaryDto(r.Id, r.Name, r.IsSystem, r.ForbidsFinancialPermissions, financial.Contains(r.Id))).ToList())).ToList();
        return new PagedResult<UserDto>(items, page, size, total);
    }
}

/// <summary>
/// Hane dışı personel: kişi + kullanıcı açar (aktive edilmemiş). Kişi zaten varsa (TC eşleşir) telefon aynı olmalıdır.
/// Atanacak rol mali ise ayrıca mali rol yetkisi gerekir; sistem sahibi rolüne sahip kullanıcıya mali rol atanamaz.
/// </summary>
[RequirePermission(Perm.Users.Manage)]
public sealed record CreateStaffUserCommand(string FullName, string NationalId, string Phone, IReadOnlyList<Guid>? RoleIds) : ICommand<UserIdResult>;

public sealed class CreateStaffUserValidator : AbstractValidator<CreateStaffUserCommand>
{
    public CreateStaffUserValidator()
    {
        RuleFor(x => x.FullName).ValidFullName();
        RuleFor(x => x.NationalId).ValidNationalId();
        RuleFor(x => x.Phone).ValidPhone();
    }
}

internal sealed class CreateStaffUserHandler(
    AppDbContext db, IPersonRegistry registry, RoleAdministration admin, ICurrentUser me, IAuditContext audit,
    IPermissionCache cache, IPostCommitActions postCommit, TimeProvider time)
    : ICommandHandler<CreateStaffUserCommand, UserIdResult>
{
    public async Task<UserIdResult> Handle(CreateStaffUserCommand c, CancellationToken ct)
    {
        await admin.Lock(ct);
        var roleIds = (c.RoleIds ?? []).Distinct().ToList();
        var roles = await admin.LoadRoles(roleIds, ct);
        if (roles.Count != roleIds.Count) throw AccessErrors.RoleNotFound();
        audit.Details = new AuditDetails { Roles = roles.Select(r => r.ToAudit()).ToList(), Summary = "Personel kullanıcısı açıldı." };
        if (roles.Any(r => r.IsFinancial) && !me.HasPermission(Perm.Users.FinancialRolesManage))
            throw RoleAdministration.Forbidden("Mali rolü olan personel iki adımda açılır: önce kullanıcıyı rolsüz (ya da mali olmayan rollerle) açın, ardından mali rolü yönetim kurulu atasın.");
        foreach (var role in roles) admin.EnsureCanAssign(role);

        var person = await registry.FindOrCreate(c.FullName, c.NationalId, c.Phone, ct);
        var user = await registry.EnsureUser(person, ct); // pasif hesap: 409 (yeniden aktifleştirme ayrı işlem)
        audit.Details = audit.Details with { TargetUserId = user.Id };

        var existing = await admin.RolesOfUser(user.Id, ct);
        RoleRules.EnsureCompatible(existing.Concat(roles).DistinctBy(r => r.Id).ToList());

        var already = existing.Select(r => r.Id).ToHashSet();
        foreach (var role in roles.Where(r => !already.Contains(r.Id)))
            db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id, AssignedAt = time.GetUtcNow() });
        await db.SaveChangesAsync(ct);

        var userId = user.Id;
        postCommit.Add(_ => { cache.InvalidateUser(userId); return Task.CompletedTask; });
        return new UserIdResult(user.Id);
    }
}

/// <summary>Kullanıcıya rol atar. Rol mali ise <c>Users.FinancialRoles.Manage</c> (YK), değilse <c>Users.Manage</c> (SS) gerekir.</summary>
[RequirePermission(Perm.Users.Manage, Perm.Users.FinancialRolesManage)]
public sealed record AssignRoleCommand(Guid UserId, Guid RoleId) : ICommand<UserIdResult>;

internal sealed class AssignRoleHandler(
    AppDbContext db, RoleAdministration admin, IAuditContext audit, IPermissionCache cache, IPostCommitActions postCommit, TimeProvider time)
    : ICommandHandler<AssignRoleCommand, UserIdResult>
{
    public async Task<UserIdResult> Handle(AssignRoleCommand c, CancellationToken ct)
    {
        await admin.Lock(ct);
        if (!await db.Users.AnyAsync(u => u.Id == c.UserId, ct)) throw AccessErrors.UserNotFound();
        var role = await admin.LoadRole(c.RoleId, ct);
        audit.Details = new AuditDetails { TargetUserId = c.UserId, Roles = [role.ToAudit()], Summary = "Rol atandı." };
        admin.EnsureCanAssign(role);

        var current = await admin.RolesOfUser(c.UserId, ct);
        if (current.All(r => r.Id != role.Id))
        {
            RoleRules.EnsureCompatible([.. current, role]);
            db.UserRoles.Add(new UserRole { UserId = c.UserId, RoleId = c.RoleId, AssignedAt = time.GetUtcNow() });
            await db.SaveChangesAsync(ct);
        }
        var id = c.UserId;
        postCommit.Add(_ => { cache.InvalidateUser(id); return Task.CompletedTask; });
        return new UserIdResult(c.UserId);
    }
}

/// <summary>Kullanıcıdan rolü kaldırır. Mali rol için YK yetkisi gerekir; son aktif sistem sahibinin rolü kaldırılamaz.</summary>
[RequirePermission(Perm.Users.Manage, Perm.Users.FinancialRolesManage)]
public sealed record RemoveRoleCommand(Guid UserId, Guid RoleId) : ICommand<UserIdResult>;

internal sealed class RemoveRoleHandler(
    AppDbContext db, RoleAdministration admin, IAuditContext audit, IPermissionCache cache, IPostCommitActions postCommit)
    : ICommandHandler<RemoveRoleCommand, UserIdResult>
{
    public async Task<UserIdResult> Handle(RemoveRoleCommand c, CancellationToken ct)
    {
        await admin.Lock(ct);
        if (!await db.Users.AnyAsync(u => u.Id == c.UserId, ct)) throw AccessErrors.UserNotFound();
        var role = await admin.LoadRole(c.RoleId, ct); // 404: rol yok
        audit.Details = new AuditDetails { TargetUserId = c.UserId, Roles = [role.ToAudit()], Summary = "Rol kaldırıldı." };
        admin.EnsureCanAssign(role);

        var link = await db.UserRoles.FirstOrDefaultAsync(ur => ur.UserId == c.UserId && ur.RoleId == c.RoleId, ct);
        if (link is not null)
        {
            if (role.IsSystemOwner) await admin.EnsureNotLastActiveSystemOwner(c.UserId, ct);
            db.UserRoles.Remove(link);
            await db.SaveChangesAsync(ct);
        }
        var id = c.UserId;
        postCommit.Add(_ => { cache.InvalidateUser(id); return Task.CompletedTask; });
        return new UserIdResult(c.UserId);
    }
}

/// <summary>Kullanıcıyı pasifleştirir (oturum belirteci bir sonraki istekte reddedilir) ya da yeniden aktivasyona (NotActivated) alır.</summary>
[RequirePermission(Perm.Users.Manage)]
public sealed record SetUserActiveCommand(Guid UserId, bool Active) : ICommand<UserIdResult>;

internal sealed class SetUserActiveHandler(
    AppDbContext db, ICurrentUser me, RoleAdministration admin, IAuditContext audit, IPermissionCache cache, IPostCommitActions postCommit,
    SessionService sessions)
    : ICommandHandler<SetUserActiveCommand, UserIdResult>
{
    public async Task<UserIdResult> Handle(SetUserActiveCommand c, CancellationToken ct)
    {
        await admin.Lock(ct);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == c.UserId, ct) ?? throw AccessErrors.UserNotFound();
        audit.Details = new AuditDetails
        {
            TargetUserId = user.Id,
            NewUserStatus = c.Active ? (user.Status == UserStatus.Inactive ? nameof(UserStatus.NotActivated) : user.Status.ToString()) : nameof(UserStatus.Inactive),
            Summary = c.Active ? "Kullanıcı yeniden aktivasyona alındı." : "Kullanıcı pasifleştirildi.",
        };
        if (!c.Active && user.Id == me.UserId)
            throw new ApiException(ApiErrorCodes.Conflict, "Kendi hesabınızı pasifleştiremezsiniz.", StatusCodes.Status409Conflict);
        if (!c.Active)
        {
            await admin.EnsureNotLastActiveSystemOwner(user.Id, ct);
            user.Status = UserStatus.Inactive;
            await sessions.RevokeAll(user, clearPin: true, "deactivated", ct); // PIN geçersiz; oturumlar ve cihaz tanımaları iptal
        }
        else if (user.Status == UserStatus.Inactive)
        {
            user.Status = UserStatus.NotActivated; // yeniden OTP ile aktive edilir
            await sessions.RevokeAll(user, clearPin: true, "reactivated", ct); // eski PIN/oturum/cihaz geçerli kalmaz
        }
        await db.SaveChangesAsync(ct);
        var id = user.Id;
        postCommit.Add(_ => { cache.InvalidateUser(id); return Task.CompletedTask; });
        return new UserIdResult(user.Id);
    }
}

// ---- Audit görüntüleme ----
public sealed record AuditFieldChangeDto(string Field, JsonElement? Old, JsonElement? New);

/// <summary>Bir varlıktaki değişiklik. Kişisel alanlar için yalnızca alan adı (<see cref="PersonalFieldsChanged"/>) vardır; değer yoktur.</summary>
public sealed record AuditChangeDto(
    string Entity, string Key, string State, IReadOnlyList<AuditFieldChangeDto> Fields, IReadOnlyList<string> PersonalFieldsChanged);

/// <param name="ActorName">İşlemi yapanın GÜNCEL adı (kayıtta saklanmaz; okunurken çözülür).</param>
/// <param name="TargetUserName">Hedef kullanıcının GÜNCEL adı (rol atama/kaldırma vb.; kayıtta saklanmaz).</param>
/// <param name="Details">Okunabilir ayrıntı: rol adı/anahtarı, mali rol işareti, eklenen/çıkarılan izin kodları.</param>
public sealed record AuditLogDto(
    Guid Id, DateTimeOffset OccurredAt, Guid? ActorUserId, string? ActorName, Guid? OnBehalfOfHouseholdId, string Operation,
    bool Success, string? ErrorCode, bool IsSelfApproval, string? Note,
    AuditDetails? Details, string? TargetUserName, IReadOnlyList<AuditChangeDto> Changes,
    string? OperationLabel = null, string? OnBehalfOfHouseholdMemberNo = null, string? OnBehalfOfHouseholdName = null);

public sealed record AuditOperationDto(string Code, string Label);

/// <summary>
/// Audit kayıtlarını görme: Audit.View tümünü; Audit.View.Technical yalnızca teknik kayıtları (<see cref="TechnicalOperations"/>) görür.
/// </summary>
[RequirePermission(Perm.Audit.View, Perm.Audit.ViewTechnical)]
public sealed record ListAuditLogsQuery(
    string? Operation, Guid? HouseholdId, bool? SelfApprovalOnly, int Page = 1, int PageSize = 20,
    Guid? ActorUserId = null, DateTimeOffset? From = null, DateTimeOffset? To = null)
    : IQuery<PagedResult<AuditLogDto>>;

/// <summary>Çağıranın görebildiği işlem türleri (kod + Türkçe etiket). Sistem sahibi yalnızca teknik işlemleri görür.</summary>
[RequirePermission(Perm.Audit.View, Perm.Audit.ViewTechnical)]
public sealed record ListAuditOperationsQuery : IQuery<IReadOnlyList<AuditOperationDto>>;

internal sealed class ListAuditOperationsHandler(ICurrentUser user) : IQueryHandler<ListAuditOperationsQuery, IReadOnlyList<AuditOperationDto>>
{
    public Task<IReadOnlyList<AuditOperationDto>> Handle(ListAuditOperationsQuery q, CancellationToken ct)
    {
        var all = user.HasPermission(Perm.Audit.View);
        var items = AuditOperationLabels.All
            .Where(kv => !AuditPrivacy.HiddenOperations.Contains(kv.Key) && (all || TechnicalOperations.Names.Contains(kv.Key)))
            .Select(kv => new AuditOperationDto(kv.Key, kv.Value)).OrderBy(x => x.Label, StringComparer.Create(new global::System.Globalization.CultureInfo("tr-TR"), true)).ToList();
        return Task.FromResult<IReadOnlyList<AuditOperationDto>>(items);
    }
}

/// <summary>Komut olmayan, elle yazılan sistem (kurulum) audit işlem adları: TEK yer. Etiketli olmaları birim testle korunur.</summary>
public static class SystemAuditOperations
{
    public const string RoleSeed = "RolSeed";
    public const string FirstSystemOwner = "IlkSistemSahibiKurulumu";
    public const string DemoSeed = "DemoSeed";
    public const string PriceItemSeed = "FiyatKalemiSeed";
    public const string DemoLedgerSeed = "DemoCariHesapSeed";
    public const string DemoMilkSeed = "DemoSutSeed";
    public const string DemoVetSeed = "DemoVeterinerSeed";
    public const string DemoShopSeed = "DemoAlisverisAvansSeed";
    /// <summary>Onaylanıp süresi içinde ödenmeyen avansın otomatik iptali (arka plan işi; kullanıcısız sistem işlemi).</summary>
    public const string AdvanceExpiry = "AvansSureDolumu";
    /// <summary>Başlama saatine kadar onaylanmayan rezervasyon talebinin otomatik düşmesi (arka plan işi; kullanıcısız sistem işlemi).</summary>
    public const string ReservationExpiry = "RezervasyonSureDolumu";
    public static readonly string[] All = [RoleSeed, FirstSystemOwner, DemoSeed, PriceItemSeed, DemoLedgerSeed, DemoMilkSeed, DemoVetSeed, DemoShopSeed, AdvanceExpiry, ReservationExpiry];
}

/// <summary>Audit işlem türü etiketleri (TEK yer). Her komut tipi ve sistem/güvenlik olayı burada etiketlenmelidir (birim test korur).</summary>
public static class AuditOperationLabels
{
    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        [nameof(MultiKoop.Api.Modules.Households.Features.CreateHouseholdCommand)] = "Hane oluşturma",
        [nameof(MultiKoop.Api.Modules.Households.Features.UpdateHouseholdCommand)] = "Hane düzenleme",
        [nameof(MultiKoop.Api.Modules.Households.Features.ChangeResponsibleCommand)] = "Hane sorumlusu değişimi",
        [nameof(MultiKoop.Api.Modules.Households.Features.ChangeNotificationChannelCommand)] = "Bildirim kanalı değişimi",
        [nameof(MultiKoop.Api.Modules.Households.Features.SetHouseholdStatusCommand)] = "Hane pasifleştirme/aktifleştirme",
        [nameof(MultiKoop.Api.Modules.Households.Features.ApplyMemberImportCommand)] = "Excel üye içe aktarma",
        [nameof(AssignRoleCommand)] = "Rol atama",
        [nameof(RemoveRoleCommand)] = "Rol kaldırma",
        [nameof(SetRolePermissionsCommand)] = "Rol izin paketi değişikliği",
        [nameof(CreateStaffUserCommand)] = "Personel kullanıcı açma",
        [nameof(SetUserActiveCommand)] = "Kullanıcı pasifleştirme/aktifleştirme",
        [nameof(RequestOtpCommand)] = "OTP isteği",
        [nameof(SetPinWithOtpCommand)] = "OTP ile PIN belirleme",
        [nameof(LoginCommand)] = "Giriş",
        [nameof(RefreshTokenCommand)] = "Oturum yenileme",
        [nameof(LogoutCommand)] = "Çıkış",
        [nameof(ChangePinCommand)] = "PIN değiştirme",
        [nameof(ResetOtpQuotaCommand)] = "OTP kotası sıfırlama",
        [nameof(MultiKoop.Api.Modules.Notifications.MarkNotificationReadCommand)] = "Bildirim okundu işaretleme",
        [nameof(MultiKoop.Api.Modules.Notifications.MarkAllNotificationsReadCommand)] = "Tüm bildirimleri okundu işaretleme",
        [nameof(MultiKoop.Api.Modules.Notifications.RegisterPushDeviceCommand)] = "Telefonu bildirimlere kaydetme",
        [SystemAuditOperations.RoleSeed] = "Kurulum: rol ekleme",
        [SystemAuditOperations.FirstSystemOwner] = "Kurulum: ilk sistem sahibi",
        [SystemAuditOperations.DemoSeed] = "Kurulum: demo veri",
        [SystemAuditOperations.PriceItemSeed] = "Kurulum: fiyat kalemleri",
        [SystemAuditOperations.DemoLedgerSeed] = "Kurulum: demo cari hesap ve fiyatlar",
        [nameof(MultiKoop.Api.Modules.Prices.Features.CreatePriceItemCommand)] = "Fiyat kalemi tanımlama",
        [nameof(MultiKoop.Api.Modules.Prices.Features.SetPriceCommand)] = "Fiyat girme",
        [nameof(MultiKoop.Api.Modules.Prices.Features.VoidPriceVersionCommand)] = "Fiyat sürümü iptali",
        [nameof(MultiKoop.Api.Modules.Ledger.Features.ReverseLedgerEntryCommand)] = "Cari kaydı ters çevirme",
        [nameof(MultiKoop.Api.Modules.Ledger.Features.ApplyOpeningBalanceImportCommand)] = "Açılış bakiyesi içe aktarma",
        [nameof(MultiKoop.Api.Modules.Settlement.Features.SetPeriodStartDayCommand)] = "Dönem başlangıç günü ayarı",
        [nameof(MultiKoop.Api.Modules.Settlement.Features.PrepareSettlementCommand)] = "Hakediş taslağı hazırlama",
        [nameof(MultiKoop.Api.Modules.Settlement.Features.ApproveSettlementCommand)] = "Hakediş onayı ve dönem kilidi",
        [nameof(MultiKoop.Api.Modules.Settlement.Features.RecordPayoutCommand)] = "Çiftçiye ödeme kaydı",
        [SystemAuditOperations.DemoMilkSeed] = "Kurulum: demo güzergah ve süt kayıtları",
        [nameof(MultiKoop.Api.Modules.Milk.Features.RecordMilkCommand)] = "Süt kaydı",
        [nameof(MultiKoop.Api.Modules.Milk.Features.RecordMilkBatchCommand)] = "Toplu süt kaydı (offline eşitleme)",
        [nameof(MultiKoop.Api.Modules.Milk.Features.CorrectMilkRecordCommand)] = "Süt kaydı düzeltme",
        [nameof(MultiKoop.Api.Modules.Milk.Features.CreateMilkRouteCommand)] = "Güzergah oluşturma",
        [nameof(MultiKoop.Api.Modules.Milk.Features.UpdateMilkRouteCommand)] = "Güzergah düzenleme",
        [nameof(MultiKoop.Api.Modules.Milk.Features.SetMilkRouteHouseholdsCommand)] = "Güzergah hane ataması/sıralaması",
        [nameof(MultiKoop.Api.Modules.Milk.Features.SetMilkRouteCollectorsCommand)] = "Güzergah toplayıcı ataması",
        [nameof(MultiKoop.Api.Modules.Milk.Features.ExportMilkReconciliationCommand)] = "Süt mutabakat raporu dışa aktarma",
        [SystemAuditOperations.DemoShopSeed] = "Kurulum: demo veresiye ve avans",
        [SystemAuditOperations.AdvanceExpiry] = "Avans süre dolumu (otomatik iptal)",
        [nameof(MultiKoop.Api.Modules.Shop.Features.CreateCreditSaleCommand)] = "Veresiye satış girişi",
        [nameof(MultiKoop.Api.Modules.Shop.Features.CancelCreditSaleCommand)] = "Veresiye satış iptali",
        [nameof(MultiKoop.Api.Modules.Advance.Features.RequestAdvanceCommand)] = "Avans talebi",
        [nameof(MultiKoop.Api.Modules.Advance.Features.ApproveAdvanceCommand)] = "Avans onayı",
        [nameof(MultiKoop.Api.Modules.Advance.Features.RejectAdvanceCommand)] = "Avans reddi",
        [nameof(MultiKoop.Api.Modules.Advance.Features.CancelAdvanceCommand)] = "Avans talebi iptali",
        [nameof(MultiKoop.Api.Modules.Advance.Features.PayAdvanceCommand)] = "Avans ödemesi (kasadan)",
        [nameof(MultiKoop.Api.Modules.Advance.Features.ReverseAdvancePaymentCommand)] = "Avans ödemesini geri alma",
        [nameof(MultiKoop.Api.Modules.Advance.Features.SetAdvanceExpiryDaysCommand)] = "Avans geçerlilik süresi ayarı",
        [SystemAuditOperations.ReservationExpiry] = "Rezervasyon talebi süre dolumu (otomatik düşme)",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.CreateWaterPoolCommand)] = "Havuz tanımlama",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.UpdateWaterPoolCommand)] = "Havuz düzenleme/pasifleştirme",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.SetPoolWaterStatusCommand)] = "Havuz su durumu girişi",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.CreateReservationResourceCommand)] = "Kuyu/makine tanımlama",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.UpdateReservationResourceCommand)] = "Kuyu/makine düzenleme/pasifleştirme",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.SetReservationSettingsCommand)] = "Rezervasyon sınır ayarları",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.CreateReservationCommand)] = "Rezervasyon talebi",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.ApproveReservationCommand)] = "Rezervasyon onayı",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.RejectReservationCommand)] = "Rezervasyon reddi",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.CancelReservationCommand)] = "Rezervasyon iptali",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.ChangeReservationOperatorCommand)] = "Makine operatörü değişikliği",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.CompleteReservationCommand)] = "Rezervasyon kullanım girişi (cari borç)",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.MarkReservationNotUsedCommand)] = "Rezervasyon kullanılmadı işareti",
        [nameof(MultiKoop.Api.Modules.Reservations.Features.CorrectReservationUsageCommand)] = "Rezervasyon kullanım düzeltmesi",
        [nameof(MultiKoop.Api.Modules.Cash.Features.OpenCashDayCommand)] = "Kasa günü açılışı",
        [nameof(MultiKoop.Api.Modules.Cash.Features.RecordCashMovementCommand)] = "Kasaya elle giriş/çıkış",
        [nameof(MultiKoop.Api.Modules.Cash.Features.CloseCashDayCommand)] = "Kasa günü kapanışı (sayım)",
        // Veteriner (Faz 4): etiketlidir ama audit GÖRÜNÜMÜNDEN hariç tutulur (bkz. AuditPrivacy).
        [SystemAuditOperations.DemoVetSeed] = "Kurulum: demo veteriner verisi",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.CreateAnimalCommand)] = "Hayvan kaydı",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.UpdateAnimalCommand)] = "Hayvan düzenleme",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.SetAnimalStatusCommand)] = "Hayvan durumu değişikliği",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.ChangeAnimalOwnerCommand)] = "Hayvan sahip değişikliği",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.CreateVetCustomerCommand)] = "Veteriner müşteri ekleme",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.UpdateVetCustomerCommand)] = "Veteriner müşteri düzenleme",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.CreateVetPriceItemCommand)] = "Veteriner fiyat kalemi ekleme",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.UpdateVetPriceItemCommand)] = "Veteriner fiyat kalemi düzenleme",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.SetVetPriceCommand)] = "Veteriner fiyat değişikliği",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.CreateVetRecordCommand)] = "Veteriner işlemi girme",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.UpdateVetRecordCommand)] = "Veteriner işlemi düzeltme",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.CancelVetRecordCommand)] = "Veteriner işlemi iptali",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.RecordVetPaymentCommand)] = "Veteriner ödeme kaydı",
        [nameof(MultiKoop.Api.Modules.Veterinary.Features.CancelVetPaymentCommand)] = "Veteriner ödeme iptali",
        [SecurityEvents.LockApplied] = "Giriş kilidi uygulandı",
        [SecurityEvents.PinInvalidated] = "PIN geçersiz kılındı",
        [SecurityEvents.TokenTheftDetected] = "Oturum çalınma şüphesi",
        [SecurityEvents.DeviceDemoted] = "Cihaz tanıması düşürüldü",
    };

    public static string LabelFor(string operation) => All.GetValueOrDefault(operation, operation);
}

/// <summary>
/// Audit GÖRÜNÜMÜ gizliliği (Faz 4): veteriner komutlarının işlem kayıtları (müşteri, tutar, hayvan, ödeme ayrıntıları içerir) hiçbir audit görünümünde
/// listelenmez: yönetim kurulu (Audit.View) ve sistem sahibi (teknik kayıtlar) dahil. Kayıtlar yine yazılır ve değiştirilemezdir (veritabanında durur);
/// veterinerin kendi geçmişi işlem düzeltme geçmişinden okunur. Küme, Veterinary ad alanındaki TÜM komutlardan yansıma ile üretilir:
/// yeni veteriner komutu eklenince kendiliğinden gizlenir (birim test korur).
/// </summary>
public static class AuditPrivacy
{
    public static readonly string[] HiddenOperations = typeof(AuditPrivacy).Assembly.GetTypes()
        .Where(t => t is { IsAbstract: false, Namespace: not null } && t.Namespace.StartsWith("MultiKoop.Api.Modules.Veterinary", StringComparison.Ordinal)
            && t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>)))
        .Select(t => t.Name).Append(SystemAuditOperations.DemoVetSeed).ToArray();
}

public static class TechnicalOperations
{
    /// <summary>Sistem sahibinin görebildiği teknik işlemler (giriş/rol/kullanıcı yönetimi). Faz 1B giriş olaylarını ekler.</summary>
    public static readonly string[] Names =
    [
        nameof(SetRolePermissionsCommand), nameof(AssignRoleCommand), nameof(RemoveRoleCommand),
        nameof(CreateStaffUserCommand), nameof(SetUserActiveCommand), SystemAuditOperations.RoleSeed, SystemAuditOperations.FirstSystemOwner,
        // Faz 1B: giriş akışları ve güvenlik olayları (kilit, PIN geçersizleşmesi, token çalınma tespiti).
        nameof(RequestOtpCommand), nameof(SetPinWithOtpCommand), nameof(LoginCommand), nameof(RefreshTokenCommand),
        nameof(LogoutCommand), nameof(ChangePinCommand), nameof(ResetOtpQuotaCommand), SystemAuditOperations.DemoSeed,
        SecurityEvents.LockApplied, SecurityEvents.PinInvalidated, SecurityEvents.TokenTheftDetected, SecurityEvents.DeviceDemoted,
    ];
}

internal sealed class ListAuditLogsHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<ListAuditLogsQuery, PagedResult<AuditLogDto>>
{
    public async Task<PagedResult<AuditLogDto>> Handle(ListAuditLogsQuery q, CancellationToken ct)
    {
        var query = db.AuditLogs.AsNoTracking().AsQueryable();
        query = query.Where(a => !AuditPrivacy.HiddenOperations.Contains(a.Operation)); // veteriner kayıtları kimseye listelenmez
        if (!user.HasPermission(Perm.Audit.View)) query = query.Where(a => TechnicalOperations.Names.Contains(a.Operation));
        if (!string.IsNullOrWhiteSpace(q.Operation)) query = query.Where(a => a.Operation == q.Operation);
        if (q.HouseholdId is { } hid) query = query.Where(a => a.OnBehalfOfHouseholdId == hid);
        if (q.SelfApprovalOnly == true) query = query.Where(a => a.IsSelfApproval);
        if (q.ActorUserId is { } actorId) query = query.Where(a => a.ActorUserId == actorId);
        if (q.From is { } from) query = query.Where(a => a.OccurredAt >= from.ToUniversalTime());
        if (q.To is { } to) query = query.Where(a => a.OccurredAt <= to.ToUniversalTime());

        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(ct);

        var details = rows.Select(r => Parse<AuditDetails>(r.Details)).ToList();
        var userIds = rows.Where(r => r.ActorUserId is not null).Select(r => r.ActorUserId!.Value)
            .Concat(details.Where(d => d?.TargetUserId is not null).Select(d => d!.TargetUserId!.Value)).Distinct().ToList();
        // Adlar kayda yazılmaz; okunurken güncel kişi kaydından çözülür (KVKK: düzeltme/silme hakkı değişmez kayda takılmaz).
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);

        // Hane üye no + görünen ad (TC/telefon asla dönmez).
        var householdIds = rows.Where(r => r.OnBehalfOfHouseholdId is not null).Select(r => r.OnBehalfOfHouseholdId!.Value).Distinct().ToList();
        var households = await db.Households.AsNoTracking().Where(h => householdIds.Contains(h.Id))
            .Select(h => new { h.Id, h.MemberNo, h.DisplayName }).ToDictionaryAsync(h => h.Id, ct);

        var items = rows.Select((a, i) => new AuditLogDto(a.Id, a.OccurredAt, a.ActorUserId,
            a.ActorUserId is { } actor ? names.GetValueOrDefault(actor) : null,
            a.OnBehalfOfHouseholdId, a.Operation, a.Success, a.ErrorCode, a.IsSelfApproval, a.Note,
            details[i], details[i]?.TargetUserId is { } target ? names.GetValueOrDefault(target) : null,
            Parse<List<AuditChangeDto>>(a.Changes) ?? [],
            AuditOperationLabels.LabelFor(a.Operation),
            a.OnBehalfOfHouseholdId is { } hh ? households.GetValueOrDefault(hh)?.MemberNo : null,
            a.OnBehalfOfHouseholdId is { } hh2 ? households.GetValueOrDefault(hh2)?.DisplayName : null)).ToList();
        return new PagedResult<AuditLogDto>(items, page, size, total);
    }

    private static T? Parse<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<T>(json, AuditRecorder.Json); }
        catch (JsonException) { return null; }
    }
}
