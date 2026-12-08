using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Security;

namespace MultiKoop.Api.Common.Cqrs;

// Yetki ve audit decorator'ları. Zincir: Loglama -> Yetki -> Doğrulama -> Audit -> Handler (bkz. CqrsServiceCollectionExtensions).

internal static class AccessGuard
{
    /// <summary>
    /// Kimlik yok -> 401 unauthorized; izin yok -> 403 forbidden. İzin bildirmeyen istek VARSAYILAN OLARAK reddedilir.
    /// </summary>
    public static void Check(Type requestType, ICurrentUser user)
    {
        var req = AccessRequirements.For(requestType);
        if (req.Kind == AccessKind.Anonymous) return;
        if (!user.IsAuthenticated)
            throw new ApiException(ApiErrorCodes.Unauthorized, "Kimlik doğrulaması gerekli.", StatusCodes.Status401Unauthorized);
        switch (req.Kind)
        {
            case AccessKind.AuthenticatedOnly:
                return;
            case AccessKind.Permission when user.HasAnyPermission(req.AnyOf.ToArray()):
                return;
            case AccessKind.Undeclared:
                throw new ApiException(ApiErrorCodes.Forbidden,
                    $"'{requestType.Name}' için izin bildirimi yok; işlem varsayılan olarak reddedildi.", StatusCodes.Status403Forbidden);
            default:
                throw new ApiException(ApiErrorCodes.Forbidden, "Bu işlem için yetkiniz yok.", StatusCodes.Status403Forbidden);
        }
    }
}

/// <summary>İzin kontrolü: izinler sunucu önbelleğinden okunur (ICurrentUser); rol adıyla kontrol yapılmaz. Doğrulamadan ÖNCE çalışır.</summary>
public sealed class AuthorizationCommandHandlerDecorator<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner, ICurrentUser user) : ICommandHandler<TCommand, TResult>, IHandlerDecorator
    where TCommand : ICommand<TResult>
{
    object IHandlerDecorator.Inner => inner;

    public async Task<TResult> Handle(TCommand command, CancellationToken cancellationToken)
    {
        AccessGuard.Check(typeof(TCommand), user);
        return await inner.Handle(command, cancellationToken);
    }
}

public sealed class AuthorizationQueryHandlerDecorator<TQuery, TResult>(
    IQueryHandler<TQuery, TResult> inner, ICurrentUser user) : IQueryHandler<TQuery, TResult>, IHandlerDecorator
    where TQuery : IQuery<TResult>
{
    object IHandlerDecorator.Inner => inner;

    public async Task<TResult> Handle(TQuery query, CancellationToken cancellationToken)
    {
        AccessGuard.Check(typeof(TQuery), user);
        return await inner.Handle(query, cancellationToken);
    }
}

/// <summary>
/// Audit: yalnızca komutlarda, yetki ve doğrulamadan geçtikten sonra. Handler ve audit kaydı aynı transaction'da yazılır;
/// handler başarısızsa iş verisi geri alınır, başarısızlık ayrı bir kayıtla (success=false) yazılır.
/// </summary>
public sealed class AuditCommandHandlerDecorator<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner, IAuditRecorder recorder, IAuditContext context) : ICommandHandler<TCommand, TResult>, IHandlerDecorator
    where TCommand : ICommand<TResult>
{
    object IHandlerDecorator.Inner => inner;

    public Task<TResult> Handle(TCommand command, CancellationToken cancellationToken)
    {
        if (command is IOnBehalfOfHousehold onBehalf) context.OnBehalfOfHouseholdId = onBehalf.OnBehalfOfHouseholdId;
        return recorder.Run(typeof(TCommand).Name, () => inner.Handle(command, cancellationToken), cancellationToken);
    }
}
