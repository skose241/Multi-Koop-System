using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MultiKoop.Api.Common.Cqrs;
using Serilog.Core;
using Serilog.Events;

namespace MultiKoop.IntegrationTests;

/// <summary>Açılış sırası (veritabanı kurulumu arka plan işlerinden önce) ve HTTP istek günlüğünün gerçek durum kodunu yazması.</summary>
public class StartupOrderAndRequestLogTests
{
    private sealed class CapturingSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();
        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
        public IReadOnlyList<LogEvent> All => _events.ToArray();

        public LogEvent SingleRequest(string path) => Assert.Single(_events, e =>
            e.Properties.TryGetValue("RequestPath", out var p) && p is ScalarValue { Value: string s } && s == path
            && e.Properties.ContainsKey("Elapsed") && e.Properties.ContainsKey("StatusCode"));
    }

    private sealed class FailingDispatcher : IDispatcher
    {
        public Task<TResult> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default) => throw new InvalidOperationException("test-beklenmeyen");
        public Task<TResult> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default) => throw new InvalidOperationException("test-beklenmeyen");
    }

    private static int StatusOf(LogEvent e) => Convert.ToInt32(((ScalarValue)e.Properties["StatusCode"]).Value);

    [DbFact]
    public async Task Database_initializer_starts_before_background_workers()
    {
        await using var factory = new ApiFactory();
        var hosted = factory.Services.GetServices<IHostedService>().ToList();

        var initializer = hosted.FindIndex(s => s.GetType().Name == "StartupInitializer");
        var firstWorker = hosted.FindIndex(s => s is BackgroundService);

        Assert.True(initializer >= 0);
        Assert.True(firstWorker >= 0);
        Assert.True(initializer < firstWorker, "Arka plan işleri migration'dan önce başlamamalı.");
    }

    [DbFact]
    public async Task Forbidden_request_is_logged_as_403_and_not_as_error()
    {
        var sink = new CapturingSink();
        await using var factory = new ApiFactory(configureServices: s => s.AddSingleton<ILogEventSink>(sink));
        var user = await factory.CreateUser([], withHousehold: true);

        var response = await factory.ClientFor(user.UserId).GetAsync("/api/vet/records");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var log = sink.SingleRequest("/api/vet/records");
        Assert.Equal(403, StatusOf(log));
        Assert.Equal(LogEventLevel.Information, log.Level);
    }

    [DbFact]
    public async Task Unexpected_error_is_still_logged_as_500_error_with_exception_detail()
    {
        var sink = new CapturingSink();
        await using var factory = new ApiFactory(configureServices: s =>
        {
            s.AddSingleton<ILogEventSink>(sink);
            s.RemoveAll<IDispatcher>();
            s.AddScoped<IDispatcher, FailingDispatcher>();
        });
        var user = await factory.CreateUser([], withHousehold: true);

        var response = await factory.ClientFor(user.UserId).GetAsync("/api/vet/records");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var log = sink.SingleRequest("/api/vet/records");
        Assert.Equal(500, StatusOf(log));
        Assert.Equal(LogEventLevel.Error, log.Level);
        Assert.Contains(sink.All, e => e.Level == LogEventLevel.Error && e.Exception is InvalidOperationException { Message: "test-beklenmeyen" });
    }
}
