using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;

namespace MultiKoop.UnitTests;

public class StartupAndErrorsTests
{
    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "t";
        public string ContentRootPath { get; set; } = ".";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static IConfiguration Config(string? conn) => new ConfigurationBuilder()
        .AddInMemoryCollection(conn is null ? [] : new Dictionary<string, string?> { ["ConnectionStrings:Default"] = conn })
        .Build();

    [Theory]
    [InlineData("Production", null)]
    [InlineData("Production", "")]
    [InlineData("Staging", "   ")]
    public void Missing_connection_string_outside_dev_and_testing_fails_with_clear_message(string env, string? conn)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => StartupGuards.EnsureConnectionString(Config(conn), new Env(env)));
        Assert.Contains("ConnectionStrings__Default", ex.Message);
        Assert.Contains(env, ex.Message);
    }

    [Theory]
    [InlineData("Development", null)]
    [InlineData("Testing", null)]
    [InlineData("Production", "Host=x")]
    public void Connection_string_guard_passes_when_allowed(string env, string? conn) =>
        StartupGuards.EnsureConnectionString(Config(conn), new Env(env));

    private static IConfiguration Origins(params string[] origins) => new ConfigurationBuilder()
        .AddInMemoryCollection(origins.Select((o, i) => new KeyValuePair<string, string?>($"Auth:AllowedOrigins:{i}", o))).Build();

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Production_requires_allowed_origins_for_cookie_mode(string env)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => StartupGuards.EnsureAuthOrigins(Origins(), new Env(env)));
        Assert.Contains("Auth__AllowedOrigins__0", ex.Message);
        Assert.Throws<InvalidOperationException>(() => StartupGuards.EnsureAuthOrigins(Origins("geçersiz"), new Env(env)));
        StartupGuards.EnsureAuthOrigins(Origins("https://koop.example.com"), new Env(env));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void Dev_and_testing_do_not_require_allowed_origins(string env) => StartupGuards.EnsureAuthOrigins(Origins(), new Env(env));

    private sealed class ThrowingProblemService : IProblemDetailsService
    {
        public ValueTask WriteAsync(ProblemDetailsContext context) => throw new InvalidOperationException("yazılmamalı");
        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context) => throw new InvalidOperationException("yazılmamalı");
    }

    private sealed class CapturingLogger : ILogger<ApiExceptionHandler>
    {
        public List<LogLevel> Levels { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Levels.Add(logLevel);
    }

    [Fact]
    public async Task Client_abort_is_not_logged_and_does_not_produce_500()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var ctx = new DefaultHttpContext { RequestAborted = cts.Token };
        var logger = new CapturingLogger();
        var handler = new ApiExceptionHandler(new ThrowingProblemService(), logger);

        var handled = await handler.TryHandleAsync(ctx, new OperationCanceledException(cts.Token), default);

        Assert.True(handled);
        Assert.Empty(logger.Levels);
        Assert.NotEqual(500, ctx.Response.StatusCode);
        Assert.Equal(ApiExceptionHandler.StatusCodeClientClosedRequest, ctx.Response.StatusCode);
    }

    [Fact]
    public async Task Cancellation_without_client_abort_is_still_an_unexpected_error()
    {
        var ctx = new DefaultHttpContext();
        var logger = new CapturingLogger();
        var handler = new ApiExceptionHandler(new NoopProblemService(), logger);

        await handler.TryHandleAsync(ctx, new OperationCanceledException(), default);

        Assert.Equal([LogLevel.Error], logger.Levels);
        Assert.Equal(500, ctx.Response.StatusCode);
    }

    private sealed class NoopProblemService : IProblemDetailsService
    {
        public ValueTask WriteAsync(ProblemDetailsContext context) => ValueTask.CompletedTask;
        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context) => ValueTask.FromResult(true);
    }

    [Fact]
    public void ApiProblem_code_enum_comes_from_ApiErrorCodes_constants()
    {
        var expected = typeof(ApiErrorCodes).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!);
        Assert.Equal(expected.OrderBy(x => x), ApiProblemOpenApi.ErrorCodes.OrderBy(x => x));
        Assert.Contains(ApiErrorCodes.NotFound, ApiProblemOpenApi.ErrorCodes);
    }
}
