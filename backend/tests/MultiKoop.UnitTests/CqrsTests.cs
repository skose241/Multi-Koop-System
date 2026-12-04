using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;

namespace MultiKoop.UnitTests;

[AnonymousAccess]
public sealed record Ping(string Name) : ICommand<string>;
[AnonymousAccess]
public sealed record Boom(string Name) : ICommand<string>;
[AnonymousAccess]
public sealed record Echo(string Text) : IQuery<string>;

public sealed class PingHandler : ICommandHandler<Ping, string>
{
    public static int Calls;
    public Task<string> Handle(Ping command, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        return Task.FromResult($"pong {command.Name}");
    }
}

public sealed class EchoHandler : IQueryHandler<Echo, string>
{
    public Task<string> Handle(Echo query, CancellationToken ct) => Task.FromResult(query.Text);
}

public sealed class PingValidator : AbstractValidator<Ping>
{
    public PingValidator() => RuleFor(x => x.Name).NotEmpty().WithMessage("Ad zorunludur.");
}

public sealed class PassThroughRecorder : MultiKoop.Api.Common.Auditing.IAuditRecorder
{
    public Task<TResult> Run<TResult>(string operation, Func<Task<TResult>> work, CancellationToken ct) => work();
}

public sealed class FakeUser(bool authenticated = false, params string[] permissions) : MultiKoop.Api.Common.Security.ICurrentUser
{
    public bool IsAuthenticated => authenticated;
    public Guid? UserId => authenticated ? Guid.Parse("00000000-0000-0000-0000-000000000001") : null;
    public Guid? HouseholdId { get; init; }
    public MultiKoop.Api.Common.Security.UserAccess? Access => null;
    public bool HasPermission(string code) => permissions.Contains(code);
    public bool HasAnyPermission(params string[] codes) => codes.Any(HasPermission);
    public MultiKoop.Api.Common.Security.AccessScope ScopeFor(string allCode, string ownCode) =>
        HasPermission(allCode) ? MultiKoop.Api.Common.Security.AccessScope.All
        : HasPermission(ownCode) && HouseholdId is not null ? MultiKoop.Api.Common.Security.AccessScope.Own
        : MultiKoop.Api.Common.Security.AccessScope.None;
}

public class CqrsTests
{
    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<MultiKoop.Api.Common.Security.ICurrentUser>(new FakeUser());
        services.AddScoped<MultiKoop.Api.Common.Auditing.IAuditContext, MultiKoop.Api.Common.Auditing.AuditContext>();
        services.AddScoped<MultiKoop.Api.Common.Auditing.IAuditRecorder, PassThroughRecorder>();
        services.AddCqrs(typeof(CqrsTests).Assembly);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Dispatcher_routes_command_and_query_to_handlers()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Assert.Equal("pong Ali", await dispatcher.Send(new Ping("Ali")));
        Assert.Equal("merhaba", await dispatcher.Query(new Echo("merhaba")));
    }

    private static List<Type> Layers(object handler)
    {
        var layers = new List<Type>();
        while (handler is IHandlerDecorator d)
        {
            layers.Add(handler.GetType().GetGenericTypeDefinition());
            handler = d.Inner;
        }
        layers.Add(handler.GetType());
        return layers;
    }

    [Fact]
    public void Command_chain_is_logging_authorization_validation_audit_handler()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<Ping, string>>();

        Assert.Equal(
        [
            typeof(LoggingCommandHandlerDecorator<,>),
            typeof(AuthorizationCommandHandlerDecorator<,>),
            typeof(ValidationCommandHandlerDecorator<,>),
            typeof(AuditCommandHandlerDecorator<,>),
            typeof(PingHandler),
        ], Layers(handler));
    }

    [Fact]
    public void Query_chain_is_logging_authorization_validation_handler_without_audit()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<IQueryHandler<Echo, string>>();

        Assert.Equal(
        [
            typeof(LoggingQueryHandlerDecorator<,>),
            typeof(AuthorizationQueryHandlerDecorator<,>),
            typeof(ValidationQueryHandlerDecorator<,>),
            typeof(EchoHandler),
        ], Layers(handler));
    }

    [Fact]
    public async Task Cancelled_request_is_logged_as_information_not_error()
    {
        var logger = new CapturingLogger<LoggingCommandHandlerDecorator<Boom, string>>();
        var decorator = new LoggingCommandHandlerDecorator<Boom, string>(new CancellingHandler(), logger);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.Handle(new Boom("x"), cts.Token));

        Assert.Single(logger.Levels);
        Assert.Equal(LogLevel.Information, logger.Levels[0]);
        Assert.Contains("iptal", logger.Messages[0]);
    }

    private sealed class CancellingHandler : ICommandHandler<Boom, string>
    {
        public Task<string> Handle(Boom command, CancellationToken ct) => throw new OperationCanceledException(ct);
    }

    [Fact]
    public async Task Validation_failure_does_not_call_handler_and_reports_field_errors()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        var before = PingHandler.Calls;

        var ex = await Assert.ThrowsAsync<RequestValidationException>(() => dispatcher.Send(new Ping("")));

        Assert.Equal(before, PingHandler.Calls);
        Assert.Equal(["Ad zorunludur."], ex.Errors["name"]);
    }

    [Fact]
    public async Task Validation_passes_when_valid_and_handler_runs()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var before = PingHandler.Calls;
        await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new Ping("Veli"));
        Assert.Equal(before + 1, PingHandler.Calls);
    }

    [Fact]
    public async Task Validation_decorator_without_validators_calls_inner()
    {
        var decorator = new ValidationQueryHandlerDecorator<Echo, string>(new EchoHandler(), []);
        Assert.Equal("x", await decorator.Handle(new Echo("x"), default));
    }

    [Fact]
    public async Task Logging_decorator_rethrows_and_does_not_log_request_values()
    {
        var logger = new CapturingLogger<LoggingCommandHandlerDecorator<Boom, string>>();
        var decorator = new LoggingCommandHandlerDecorator<Boom, string>(
            new ThrowingHandler(), logger);

        await Assert.ThrowsAsync<ApiException>(() => decorator.Handle(new Boom("12345678901"), default));

        Assert.Single(logger.Messages);
        Assert.Contains("Boom", logger.Messages[0]);
        Assert.DoesNotContain("12345678901", logger.Messages[0]);
    }

    private sealed class ThrowingHandler : ICommandHandler<Boom, string>
    {
        public Task<string> Handle(Boom command, CancellationToken ct) =>
            throw new ApiException(ApiErrorCodes.Conflict, "Çakışma", 409);
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public List<LogLevel> Levels { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
            Messages.Add(formatter(state, exception));
        }
    }
}
