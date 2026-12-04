namespace MultiKoop.Api.Common.Cqrs;

/// <summary>Durumu değiştiren işlem (yazma).</summary>
public interface ICommand<TResult>;

/// <summary>Durumu değiştirmeyen sorgu (okuma).</summary>
public interface IQuery<TResult>;

public interface ICommandHandler<in TCommand, TResult> where TCommand : ICommand<TResult>
{
    Task<TResult> Handle(TCommand command, CancellationToken cancellationToken);
}

public interface IQueryHandler<in TQuery, TResult> where TQuery : IQuery<TResult>
{
    Task<TResult> Handle(TQuery query, CancellationToken cancellationToken);
}

/// <summary>Komut ve sorguları ilgili handler'a (decorator zinciri dahil) yönlendirir.</summary>
public interface IDispatcher
{
    Task<TResult> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default);
    Task<TResult> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default);
}
