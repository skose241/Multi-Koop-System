namespace MultiKoop.Api.Common.Cqrs;

// Zincirdeki yerleri şimdiden ayrılmış, içleri Faz 1'de doldurulacak geçişli (no-op) decorator'lar.
// Zincir: Loglama -> Yetki -> Doğrulama -> Audit -> Handler (bkz. CqrsServiceCollectionExtensions).

/// <summary>Faz 1: izin kontrolü (sunucu önbelleğinden izin okunur; rol adıyla kontrol yapılmaz). Şimdilik geçişli.</summary>
public sealed class AuthorizationCommandHandlerDecorator<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner) : ICommandHandler<TCommand, TResult>, IHandlerDecorator
    where TCommand : ICommand<TResult>
{
    object IHandlerDecorator.Inner => inner;

    // Faz 1: gerekli izin yoksa ApiException(Forbidden) fırlat; doğrulama mesajı yetkisiz isteğe sızmamalı.
    public Task<TResult> Handle(TCommand command, CancellationToken cancellationToken) =>
        inner.Handle(command, cancellationToken);
}

/// <summary>Faz 1: izin kontrolü. Şimdilik geçişli.</summary>
public sealed class AuthorizationQueryHandlerDecorator<TQuery, TResult>(
    IQueryHandler<TQuery, TResult> inner) : IQueryHandler<TQuery, TResult>, IHandlerDecorator
    where TQuery : IQuery<TResult>
{
    object IHandlerDecorator.Inner => inner;

    // Faz 1: izin kontrolü.
    public Task<TResult> Handle(TQuery query, CancellationToken cancellationToken) =>
        inner.Handle(query, cancellationToken);
}

/// <summary>
/// Faz 1: "kim adına" kaydı (işlemi yapan kullanıcı + adına yapılan hane ayrı alanlar; çalışanın kendi
/// talebini onaylaması işaretlenir). Yalnızca komutlarda. Şimdilik geçişli.
/// </summary>
public sealed class AuditCommandHandlerDecorator<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner) : ICommandHandler<TCommand, TResult>, IHandlerDecorator
    where TCommand : ICommand<TResult>
{
    object IHandlerDecorator.Inner => inner;

    // Faz 1: yetki ve doğrulamadan geçen komut için audit kaydı yaz.
    public Task<TResult> Handle(TCommand command, CancellationToken cancellationToken) =>
        inner.Handle(command, cancellationToken);
}
