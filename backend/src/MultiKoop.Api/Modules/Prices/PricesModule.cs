using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Prices.Features;
using MultiKoop.Api.Modules.Prices.Services;

namespace MultiKoop.Api.Modules.Prices;

public sealed record CreatePriceItemRequest(string Code, string Name, LedgerUnit Unit, string Module);
public sealed record VoidPriceVersionRequest(string Reason);
public sealed record SetPriceRequest(decimal Price, DateOnly ValidFrom, string? Note);

public static class PricesModule
{
    public static IServiceCollection AddPricesModule(this IServiceCollection services)
    {
        services.AddScoped<IPriceCatalog, PriceCatalog>();
        return services;
    }

    public static IEndpointRouteBuilder MapPricesEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/prices").WithTags("Fiyatlar").RequireAuthorization();

        g.MapGet("items", (IDispatcher d, CancellationToken ct) => d.Query(new ListPriceItemsQuery(), ct))
            .WithName("ListPriceItems").WithSummary("Fiyat kalemleri, güncel ve sıradaki fiyat (giriş yapmış herkes görür).").Produces<IReadOnlyList<PriceItemDto>>();

        g.MapGet("items/{id:guid}/history", (IDispatcher d, Guid id, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct) =>
                d.Query(new GetPriceHistoryQuery(id, from, to), ct))
            .WithName("GetPriceHistory").WithSummary("Fiyat geçmişi (grafik için eskiden yeniye basamaklı noktalar; herkes görür).").Produces<PriceHistoryDto>();

        g.MapGet("items/{id:guid}/price-at", (IDispatcher d, Guid id, DateTimeOffset? at, CancellationToken ct) => d.Query(new GetPriceAtQuery(id, at), ct))
            .WithName("GetPriceAt").WithSummary("Belirli andaki fiyat (boşsa şimdi).").Produces<PriceAtDto>();

        g.MapPost("items", async (IDispatcher d, CreatePriceItemRequest r, CancellationToken ct) =>
            {
                var result = await d.Send(new CreatePriceItemCommand(r.Code, r.Name, r.Unit, r.Module), ct);
                return Results.Created($"/api/prices/items/{result.Id}/history", result);
            })
            .WithName("CreatePriceItem").WithSummary("Fiyat kalemi tanımlar (muhasebe).").Produces<PriceItemIdResult>(StatusCodes.Status201Created);

        g.MapPost("items/{id:guid}/versions", (IDispatcher d, Guid id, SetPriceRequest r, CancellationToken ct) =>
                d.Send(new SetPriceCommand(id, r.Price, r.ValidFrom, r.Note), ct))
            .WithName("SetPrice")
            .WithSummary("Yeni fiyat sürümü ekler (üzerine yazılmaz; geçerlilik en erken yarın); herkese uygulama içi bildirim gider (muhasebe).")
            .Produces<PriceVersionIdResult>();

        g.MapPost("versions/{id:guid}/void", (IDispatcher d, Guid id, VoidPriceVersionRequest r, CancellationToken ct) =>
                d.Send(new VoidPriceVersionCommand(id, r.Reason), ct))
            .WithName("VoidPriceVersion")
            .WithSummary("Henüz yürürlüğe girmemiş fiyat sürümünü iptal eder (silinmez; gerekçeyle işaretlenir); herkese bildirim gider (muhasebe).")
            .Produces<PriceVersionIdResult>();

        return app;
    }
}
