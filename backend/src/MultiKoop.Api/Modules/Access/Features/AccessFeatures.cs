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

namespace MultiKoop.Api.Modules.Access.Features;

public sealed record RoleSummaryDto(Guid Id, string Name, bool IsSystem, bool ForbidsFinancialPermissions);
public sealed record RoleDetailDto(Guid Id, string Name, bool IsSystem, bool ForbidsFinancialPermissions, IReadOnlyList<string> Permissions);
public sealed record PermissionDto(string Code, string Name, string Group, bool IsFinancial, PermissionScope Scope);
public sealed record UserDto(
    Guid Id, Guid PersonId, string FullName, string MaskedNationalId, string Phone, UserStatus Status,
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
[RequirePermission(Perm.Roles.Manage, Perm.Users.Manage)]
public sealed record ListPermissionsQuery : IQuery<IReadOnlyList<PermissionDto>>;

internal sealed class ListPermissionsHandler : IQueryHandler<ListPermissionsQuery, IReadOnlyList<PermissionDto>>
{
    public Task<IReadOnlyList<PermissionDto>> Handle(ListPermissionsQuery q, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PermissionDto>>(PermissionCatalog.Definitions
            .Select(p => new PermissionDto(p.Code, p.Name, p.Group, p.IsFinancial, p.Scope)).ToList());
}

[RequirePermission(Perm.Roles.Manage, Perm.Users.Manage)]
public sealed record ListRolesQuery : IQuery<IReadOnlyList<RoleDetailDto>>;

internal sealed class ListRolesHandler(AppDbContext db) : IQueryHandler<ListRolesQuery, IReadOnlyList<RoleDetailDto>>
{
    public async Task<IReadOnlyList<RoleDetailDto>> Handle(ListRolesQuery q, CancellationToken ct)
    {
        var roles = await db.Roles.AsNoTracking().Include(r => r.Permissions).OrderBy(r => r.Name).ToListAsync(ct);
        return roles.Select(r => new RoleDetailDto(r.Id, r.Name, r.IsSystem, r.ForbidsFinancialPermissions,
            r.Permissions.Select(p => p.PermissionCode).Where(PermissionCatalog.Exists).Order().ToList())).ToList();
    }
}

/// <summary>Rolün izin paketini TAMAMEN değiştirir. Sistem sahibi rolüne mali izin eklenemez. Etkisi bir sonraki istekte görülür.</summary>
[RequirePermission(Perm.Roles.Manage)]
public sealed record SetRolePermissionsCommand(Guid RoleId, IReadOnlyList<string> Permissions) : ICommand<RoleIdResult>;

public sealed class SetRolePermissionsValidator : AbstractValidator<SetRolePermissionsCommand>
{
    public SetRolePermissionsValidator() =>
        RuleFor(x => x.Permissions).NotNull().WithMessage("İzin listesi zorunludur.");
}

internal sealed class SetRolePermissionsHandler(AppDbContext db, IPermissionCache cache, IPostCommitActions postCommit)
    : ICommandHandler<SetRolePermissionsCommand, RoleIdResult>
{
    public async Task<RoleIdResult> Handle(SetRolePermissionsCommand c, CancellationToken ct)
    {
        var role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == c.RoleId, ct)
            ?? throw AccessErrors.RoleNotFound();
        var wanted = c.Permissions.Distinct(StringComparer.Ordinal).ToList();
        RoleRules.EnsurePermissionsAllowed(role, wanted);

        role.Permissions.RemoveAll(p => !wanted.Contains(p.PermissionCode));
        foreach (var code in wanted.Where(w => role.Permissions.All(p => p.PermissionCode != w)))
            role.Permissions.Add(new RolePermission { RoleId = role.Id, PermissionCode = code });
        await db.SaveChangesAsync(ct);

        var roleId = role.Id;
        postCommit.Add(token => cache.InvalidateRole(roleId, token));
        return new RoleIdResult(role.Id);
    }
}

// ---- Kullanıcılar ----
[RequirePermission(Perm.Users.Manage)]
public sealed record ListUsersQuery(string? Search, int Page = 1, int PageSize = 20) : IQuery<PagedResult<UserDto>>;

internal sealed class ListUsersHandler(AppDbContext db, INationalIdProtector protector) : IQueryHandler<ListUsersQuery, PagedResult<UserDto>>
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
        var roles = await db.UserRoles.AsNoTracking().Where(ur => userIds.Contains(ur.UserId))
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, Role = new RoleSummaryDto(r.Id, r.Name, r.IsSystem, r.ForbidsFinancialPermissions) })
            .ToListAsync(ct);
        var households = await db.HouseholdResponsibles.AsNoTracking().Where(r => personIds.Contains(r.PersonId) && r.ValidTo == null)
            .Join(db.Households, r => r.HouseholdId, h => h.Id, (r, h) => new { r.PersonId, h.MemberNo }).ToDictionaryAsync(x => x.PersonId, x => x.MemberNo, ct);

        var items = users.Select(u => new UserDto(u.Id, u.PersonId, u.Person.FullName,
            NationalId.Mask(protector.Decrypt(u.Person.NationalIdEncrypted)), u.Person.Phone, u.Status,
            households.GetValueOrDefault(u.PersonId),
            roles.Where(r => r.UserId == u.Id).Select(r => r.Role).ToList())).ToList();
        return new PagedResult<UserDto>(items, page, size, total);
    }
}

/// <summary>Hane dışı personel: kişi + kullanıcı açar (aktive edilmemiş). Kişi zaten varsa (TC eşleşir) telefon aynı olmalıdır.</summary>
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
    AppDbContext db, IPersonRegistry registry, IPermissionCache cache, IPostCommitActions postCommit, TimeProvider time)
    : ICommandHandler<CreateStaffUserCommand, UserIdResult>
{
    public async Task<UserIdResult> Handle(CreateStaffUserCommand c, CancellationToken ct)
    {
        var person = await registry.FindOrCreate(c.FullName, c.NationalId, c.Phone, ct);
        var user = await registry.EnsureUser(person, ct);

        var roleIds = (c.RoleIds ?? []).Distinct().ToList();
        var roles = await db.Roles.Where(r => roleIds.Contains(r.Id)).ToListAsync(ct);
        if (roles.Count != roleIds.Count) throw AccessErrors.RoleNotFound();
        var already = await db.UserRoles.Where(ur => ur.UserId == user.Id).Select(ur => ur.RoleId).ToListAsync(ct);
        foreach (var role in roles.Where(r => !already.Contains(r.Id)))
            db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id, AssignedAt = time.GetUtcNow() });
        await db.SaveChangesAsync(ct);

        var userId = user.Id;
        postCommit.Add(_ => { cache.InvalidateUser(userId); return Task.CompletedTask; });
        return new UserIdResult(user.Id);
    }
}

[RequirePermission(Perm.Users.Manage)]
public sealed record AssignRoleCommand(Guid UserId, Guid RoleId) : ICommand<UserIdResult>;

internal sealed class AssignRoleHandler(AppDbContext db, IPermissionCache cache, IPostCommitActions postCommit, TimeProvider time)
    : ICommandHandler<AssignRoleCommand, UserIdResult>
{
    public async Task<UserIdResult> Handle(AssignRoleCommand c, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == c.UserId, ct)) throw AccessErrors.UserNotFound();
        if (!await db.Roles.AnyAsync(r => r.Id == c.RoleId, ct)) throw AccessErrors.RoleNotFound();
        if (!await db.UserRoles.AnyAsync(ur => ur.UserId == c.UserId && ur.RoleId == c.RoleId, ct))
        {
            db.UserRoles.Add(new UserRole { UserId = c.UserId, RoleId = c.RoleId, AssignedAt = time.GetUtcNow() });
            await db.SaveChangesAsync(ct);
        }
        var id = c.UserId;
        postCommit.Add(_ => { cache.InvalidateUser(id); return Task.CompletedTask; });
        return new UserIdResult(c.UserId);
    }
}

[RequirePermission(Perm.Users.Manage)]
public sealed record RemoveRoleCommand(Guid UserId, Guid RoleId) : ICommand<UserIdResult>;

internal sealed class RemoveRoleHandler(AppDbContext db, IPermissionCache cache, IPostCommitActions postCommit)
    : ICommandHandler<RemoveRoleCommand, UserIdResult>
{
    public async Task<UserIdResult> Handle(RemoveRoleCommand c, CancellationToken ct)
    {
        var link = await db.UserRoles.FirstOrDefaultAsync(ur => ur.UserId == c.UserId && ur.RoleId == c.RoleId, ct);
        if (link is not null)
        {
            // Kilitlenme koruması: sistemdeki son sistem sahibinin rolü kaldırılamaz.
            var role = await db.Roles.FirstAsync(r => r.Id == c.RoleId, ct);
            if (role.Key == RoleSeed.SystemOwnerKey && await db.UserRoles.CountAsync(ur => ur.RoleId == c.RoleId, ct) <= 1)
                throw new ApiException(ApiErrorCodes.Conflict, "Son sistem sahibinin rolü kaldırılamaz.", StatusCodes.Status409Conflict);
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

internal sealed class SetUserActiveHandler(AppDbContext db, ICurrentUser me, IPermissionCache cache, IPostCommitActions postCommit)
    : ICommandHandler<SetUserActiveCommand, UserIdResult>
{
    public async Task<UserIdResult> Handle(SetUserActiveCommand c, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == c.UserId, ct) ?? throw AccessErrors.UserNotFound();
        if (!c.Active && user.Id == me.UserId)
            throw new ApiException(ApiErrorCodes.Conflict, "Kendi hesabınızı pasifleştiremezsiniz.", StatusCodes.Status409Conflict);
        if (!c.Active) user.Status = UserStatus.Inactive;
        else if (user.Status == UserStatus.Inactive) user.Status = UserStatus.NotActivated; // yeniden OTP ile aktive edilir
        await db.SaveChangesAsync(ct);
        var id = user.Id;
        postCommit.Add(_ => { cache.InvalidateUser(id); return Task.CompletedTask; });
        return new UserIdResult(user.Id);
    }
}

// ---- Audit görüntüleme ----
public sealed record AuditLogDto(
    Guid Id, DateTimeOffset OccurredAt, Guid? ActorUserId, Guid? OnBehalfOfHouseholdId, string Operation,
    bool Success, string? ErrorCode, bool IsSelfApproval, string? Note, string Changes);

/// <summary>
/// Audit kayıtlarını görme: Audit.View tümünü; Audit.View.Technical yalnızca teknik kayıtları (<see cref="TechnicalOperations"/>) görür.
/// </summary>
[RequirePermission(Perm.Audit.View, Perm.Audit.ViewTechnical)]
public sealed record ListAuditLogsQuery(string? Operation, Guid? HouseholdId, bool? SelfApprovalOnly, int Page = 1, int PageSize = 20)
    : IQuery<PagedResult<AuditLogDto>>;

public static class TechnicalOperations
{
    /// <summary>Sistem sahibinin görebildiği teknik işlemler (giriş/rol/kullanıcı yönetimi). Faz 1B giriş olaylarını ekler.</summary>
    public static readonly string[] Names =
    [
        nameof(SetRolePermissionsCommand), nameof(AssignRoleCommand), nameof(RemoveRoleCommand),
        nameof(CreateStaffUserCommand), nameof(SetUserActiveCommand), "RolSeed", "IlkSistemSahibiKurulumu",
    ];
}

internal sealed class ListAuditLogsHandler(AppDbContext db, ICurrentUser user) : IQueryHandler<ListAuditLogsQuery, PagedResult<AuditLogDto>>
{
    public async Task<PagedResult<AuditLogDto>> Handle(ListAuditLogsQuery q, CancellationToken ct)
    {
        var query = db.AuditLogs.AsNoTracking().AsQueryable();
        if (!user.HasPermission(Perm.Audit.View)) query = query.Where(a => TechnicalOperations.Names.Contains(a.Operation));
        if (!string.IsNullOrWhiteSpace(q.Operation)) query = query.Where(a => a.Operation == q.Operation);
        if (q.HouseholdId is { } hid) query = query.Where(a => a.OnBehalfOfHouseholdId == hid);
        if (q.SelfApprovalOnly == true) query = query.Where(a => a.IsSelfApproval);

        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(a => a.OccurredAt).Skip((page - 1) * size).Take(size)
            .Select(a => new AuditLogDto(a.Id, a.OccurredAt, a.ActorUserId, a.OnBehalfOfHouseholdId, a.Operation,
                a.Success, a.ErrorCode, a.IsSelfApproval, a.Note, a.Changes)).ToListAsync(ct);
        return new PagedResult<AuditLogDto>(items, page, size, total);
    }
}
