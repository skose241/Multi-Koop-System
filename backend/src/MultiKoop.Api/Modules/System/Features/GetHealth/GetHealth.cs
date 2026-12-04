using System.Reflection;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Persistence;

namespace MultiKoop.Api.Modules.System.Features.GetHealth;

[AnonymousAccess]
public sealed record GetHealthQuery : IQuery<HealthResponse>;

/// <param name="Status">Her zaman "ok" (API ayakta).</param>
/// <param name="Version">Uygulama sürümü.</param>
/// <param name="Database">"ok" veya "unavailable".</param>
public sealed record HealthResponse(string Status, string Version, string Database);

internal sealed class GetHealthHandler(AppDbContext db) : IQueryHandler<GetHealthQuery, HealthResponse>
{
    public async Task<HealthResponse> Handle(GetHealthQuery query, CancellationToken cancellationToken)
    {
        bool canConnect;
        try { canConnect = await db.Database.CanConnectAsync(cancellationToken); }
        catch (Exception) when (!cancellationToken.IsCancellationRequested) { canConnect = false; }

        var version = typeof(GetHealthHandler).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        return new HealthResponse("ok", version.Split('+')[0], canConnect ? "ok" : "unavailable");
    }
}

internal static class GetHealthEndpoint
{
    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("/api/health", (IDispatcher dispatcher, CancellationToken ct) =>
                dispatcher.Query(new GetHealthQuery(), ct))
            .WithName("GetHealth")
            .WithTags("Sistem")
            .WithSummary("API ve veritabanı durumunu döner.")
            .Produces<HealthResponse>();
}
