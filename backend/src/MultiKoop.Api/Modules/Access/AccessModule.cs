using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Features;
using MultiKoop.Api.Modules.Access.Services;

namespace MultiKoop.Api.Modules.Access;

public sealed record SetRolePermissionsRequest(IReadOnlyList<string> Permissions);
public sealed record CreateStaffUserRequest(string FullName, string NationalId, string Phone, IReadOnlyList<Guid>? RoleIds);

public static class AccessModule
{
    public static IServiceCollection AddAccessModule(this IServiceCollection services)
    {
        services.AddSingleton<IUserAccessLoader, UserAccessLoader>();
        services.AddSingleton<IPermissionCache, PermissionCache>();
        services.AddScoped<IPersonRegistry, PersonRegistry>();
        services.AddScoped<RoleAdministration>();
        services.AddScoped<IAuditCollector, AuditCollector>();
        services.AddScoped<IAuditContext, AuditContext>();
        services.AddScoped<IPostCommitActions, PostCommitActions>();
        services.AddScoped<IAuditRecorder, AuditRecorder>();
        return services;
    }

    public static IEndpointRouteBuilder MapAccessEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup("/api/me").WithTags("Kimlik ve Yetki").RequireAuthorization();
        me.MapGet("", (IDispatcher d, CancellationToken ct) => d.Query(new GetMeQuery(), ct))
            .WithName("GetMe").WithSummary("Oturumdaki kullanıcı ve etkin izinleri.").Produces<MeDto>();

        var g = app.MapGroup("/api").WithTags("Kimlik ve Yetki").RequireAuthorization();

        g.MapGet("permissions", (IDispatcher d, CancellationToken ct) => d.Query(new ListPermissionsQuery(), ct))
            .WithName("ListPermissions").WithSummary("İzin kataloğu.").Produces<IReadOnlyList<PermissionDto>>();
        g.MapGet("roles", (IDispatcher d, CancellationToken ct) => d.Query(new ListRolesQuery(), ct))
            .WithName("ListRoles").WithSummary("Roller ve izin paketleri.").Produces<IReadOnlyList<RoleDetailDto>>();
        g.MapPut("roles/{id:guid}/permissions", (IDispatcher d, Guid id, SetRolePermissionsRequest r, CancellationToken ct) =>
                d.Send(new SetRolePermissionsCommand(id, r.Permissions), ct))
            .WithName("SetRolePermissions").WithSummary("Rolün izin paketini değiştirir (sistem sahibi rolüne mali izin eklenemez).")
            .Produces<RoleIdResult>();

        g.MapGet("users", (IDispatcher d, string? search, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListUsersQuery(search, page ?? 1, pageSize ?? 20), ct))
            .WithName("ListUsers").WithSummary("Kullanıcıları listeler (TC maskeli).").Produces<MultiKoop.Api.Common.PagedResult<UserDto>>();
        g.MapPost("users", async (IDispatcher d, CreateStaffUserRequest r, CancellationToken ct) =>
            {
                var result = await d.Send(new CreateStaffUserCommand(r.FullName, r.NationalId, r.Phone, r.RoleIds), ct);
                return Results.Created($"/api/users/{result.Id}", result);
            })
            .WithName("CreateStaffUser").WithSummary("Hane dışı personel: kişi + kullanıcı açar.").Produces<UserIdResult>(StatusCodes.Status201Created);
        g.MapPost("users/{id:guid}/roles/{roleId:guid}", (IDispatcher d, Guid id, Guid roleId, CancellationToken ct) =>
                d.Send(new AssignRoleCommand(id, roleId), ct))
            .WithName("AssignRole").WithSummary("Kullanıcıya rol atar.").Produces<UserIdResult>();
        g.MapDelete("users/{id:guid}/roles/{roleId:guid}", (IDispatcher d, Guid id, Guid roleId, CancellationToken ct) =>
                d.Send(new RemoveRoleCommand(id, roleId), ct))
            .WithName("RemoveRole").WithSummary("Kullanıcıdan rolü kaldırır.").Produces<UserIdResult>();
        g.MapPost("users/{id:guid}/deactivate", (IDispatcher d, Guid id, CancellationToken ct) => d.Send(new SetUserActiveCommand(id, false), ct))
            .WithName("DeactivateUser").WithSummary("Kullanıcıyı pasifleştirir.").Produces<UserIdResult>();
        g.MapPost("users/{id:guid}/reactivate", (IDispatcher d, Guid id, CancellationToken ct) => d.Send(new SetUserActiveCommand(id, true), ct))
            .WithName("ReactivateUser").WithSummary("Pasif kullanıcıyı yeniden aktivasyona (OTP) alır.").Produces<UserIdResult>();

        g.MapGet("audit-logs", (IDispatcher d, string? operation, Guid? householdId, bool? selfApprovalOnly, Guid? actorUserId, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListAuditLogsQuery(operation, householdId, selfApprovalOnly, page ?? 1, pageSize ?? 20, actorUserId, from, to), ct))
            .WithName("ListAuditLogs").WithSummary("İşlem kayıtları (yönetim kurulu tümü; sistem sahibi yalnızca teknik kayıtlar).")
            .Produces<MultiKoop.Api.Common.PagedResult<AuditLogDto>>();
        g.MapGet("audit-logs/operations", (IDispatcher d, CancellationToken ct) => d.Query(new ListAuditOperationsQuery(), ct))
            .WithName("ListAuditOperations").WithSummary("Görülebilen işlem türleri (kod + Türkçe etiket; sistem sahibi için yalnızca teknik işlemler).")
            .Produces<IReadOnlyList<AuditOperationDto>>();
        return app;
    }
}
