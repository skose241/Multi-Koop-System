using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Modules.Shop.Features;

namespace MultiKoop.Api.Modules.Shop;

public sealed record CreateCreditSaleRequest(Guid ClientId, Guid HouseholdId, decimal Amount, string ReceiptNo, string? Description, DateOnly? SaleDate);
public sealed record CancelCreditSaleRequest(string Reason);

/// <summary>Alışveriş merkezi (Faz 6): veresiye satış girişi. Hane kendi alışverişini cari hesap dökümünden görür (source=Shop süzgeci).</summary>
public static class ShopModule
{
    public static IServiceCollection AddShopModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ShopOptions>(configuration.GetSection(ShopOptions.Section));
        return services;
    }

    public static IEndpointRouteBuilder MapShopEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/shop").WithTags("Alışveriş").RequireAuthorization();

        g.MapPost("credit-sales", (IDispatcher d, CreateCreditSaleRequest r, CancellationToken ct) =>
                d.Send(new CreateCreditSaleCommand(r.ClientId, r.HouseholdId, r.Amount, r.ReceiptNo, r.Description, r.SaleDate), ct))
            .WithName("CreateCreditSale")
            .WithSummary("Veresiye satış girer (hane + fiş toplamı; istemci UUID'siyle idempotent: aynı UUID + aynı veri 200 alreadyExisted, farklı veri 409; fiş no zorunlu, aynı hanede aynı yıl içinde aynı fiş no 409 receipt_no_exists). Cari hesaba kesinti olarak yazılır.")
            .Produces<CreditSaleResultDto>();

        g.MapPost("credit-sales/{id:guid}/cancel", (IDispatcher d, Guid id, CancelCreditSaleRequest r, CancellationToken ct) => d.Send(new CancelCreditSaleCommand(id, r.Reason), ct))
            .WithName("CancelCreditSale")
            .WithSummary("Veresiye satışı iptal eder (gerekçe zorunlu; kasiyer yalnızca kendi satışını ve girdiği gün, muhasebe sonrasında da). Cari hesapta ters kayıt yazılır.")
            .Produces<CreditSaleDto>();

        g.MapGet("credit-sales", (IDispatcher d, DateOnly? from, DateOnly? to, Guid? householdId, string? search, bool? includeCancelled, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListCreditSalesQuery(from, to, householdId, search, includeCancelled ?? true, page ?? 1, pageSize ?? 50), ct))
            .WithName("ListCreditSales").WithSummary("Veresiye satış listesi (personel; tarih, hane, fiş no/açıklama süzgeçli, sayfalı) ve iptal edilmemişlerin toplamı.")
            .Produces<CreditSaleListDto>();

        g.MapGet("credit-sales/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetCreditSaleQuery(id), ct))
            .WithName("GetCreditSale").WithSummary("Veresiye satış ayrıntısı (personel).").Produces<CreditSaleDto>();

        return app;
    }
}
