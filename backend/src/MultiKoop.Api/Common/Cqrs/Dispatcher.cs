using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

namespace MultiKoop.Api.Common.Cqrs;

public sealed class Dispatcher(IServiceProvider serviceProvider) : IDispatcher
{
    // İstek tipi başına bir kez üretilen, tipe duyarlı çağrı sarmalayıcıları.
    private static readonly ConcurrentDictionary<Type, object> Wrappers = new();

    public Task<TResult> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var wrapper = (Wrapper<TResult>)Wrappers.GetOrAdd(
            command.GetType(),
            static t => Activator.CreateInstance(typeof(CommandWrapper<,>).MakeGenericType(t, typeof(TResult)))!);
        return wrapper.Handle(command, serviceProvider, cancellationToken);
    }

    public Task<TResult> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var wrapper = (Wrapper<TResult>)Wrappers.GetOrAdd(
            query.GetType(),
            static t => Activator.CreateInstance(typeof(QueryWrapper<,>).MakeGenericType(t, typeof(TResult)))!);
        return wrapper.Handle(query, serviceProvider, cancellationToken);
    }

    private abstract class Wrapper<TResult>
    {
        public abstract Task<TResult> Handle(object request, IServiceProvider sp, CancellationToken ct);
    }

    private sealed class CommandWrapper<TCommand, TResult> : Wrapper<TResult> where TCommand : ICommand<TResult>
    {
        public override Task<TResult> Handle(object request, IServiceProvider sp, CancellationToken ct) =>
            sp.GetRequiredService<ICommandHandler<TCommand, TResult>>().Handle((TCommand)request, ct);
    }

    private sealed class QueryWrapper<TQuery, TResult> : Wrapper<TResult> where TQuery : IQuery<TResult>
    {
        public override Task<TResult> Handle(object request, IServiceProvider sp, CancellationToken ct) =>
            sp.GetRequiredService<IQueryHandler<TQuery, TResult>>().Handle((TQuery)request, ct);
    }
}
