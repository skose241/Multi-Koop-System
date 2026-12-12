using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Excel;
using MultiKoop.Api.Modules.Households;
using MultiKoop.Api.Modules.Ledger.Features;
using MultiKoop.Api.Modules.Ledger.Services;

namespace MultiKoop.Api.Modules.Ledger;

public sealed record ReverseLedgerEntryRequest(string Reason);

public static class LedgerModule
{
    public static IServiceCollection AddLedgerModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<SettlementOptions>(configuration.GetSection(SettlementOptions.Section));
        services.AddScoped<IPeriodService, PeriodService>();
        services.AddScoped<ILedger, LedgerService>();
        services.AddScoped<OpeningBalancePlannerService>();
        return services;
    }

    public static IEndpointRouteBuilder MapLedgerEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/ledger").WithTags("Cari Hesap").RequireAuthorization();

        g.MapGet("households/{householdId:guid}/statement", (IDispatcher d, Guid householdId, Guid? periodId, int? page, int? pageSize, bool? newestFirst, string? source, CancellationToken ct) =>
                d.Query(new GetHouseholdStatementQuery(householdId, periodId, page ?? 1, pageSize ?? 50, newestFirst ?? false, source), ct))
            .WithName("GetHouseholdStatement")
            .WithSummary("Hane cari hesap dökümü (dönem süzgeçli, sayfalı; boşsa şimdiki dönem; source = kaynak modül süzgeci, örn. Shop ya da Advance). Çiftçi yalnızca kendi hanesini görür.")
            .Produces<StatementDto>();

        g.MapGet("households/{householdId:guid}/balance", (IDispatcher d, Guid householdId, CancellationToken ct) =>
                d.Query(new GetHouseholdBalanceQuery(householdId), ct))
            .WithName("GetHouseholdBalance").WithSummary("Hane bakiye özeti: güncel dönem kalemleri + önceki dönem kapanışları.")
            .Produces<BalanceOverviewDto>();

        g.MapGet("balances", (IDispatcher d, Guid? periodId, string? search, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListHouseholdBalancesQuery(periodId, search, page ?? 1, pageSize ?? 20), ct))
            .WithName("ListHouseholdBalances").WithSummary("Tüm hanelerin dönem bakiyeleri (mali izinli personel).")
            .Produces<PagedResult<HouseholdBalanceRowDto>>();

        g.MapPost("entries/{id:guid}/reverse", (IDispatcher d, Guid id, ReverseLedgerEntryRequest r, CancellationToken ct) =>
                d.Send(new ReverseLedgerEntryCommand(id, r.Reason), ct))
            .WithName("ReverseLedgerEntry").WithSummary("Cari kaydı ters kayıtla düzeltir (kayıt silinmez; ters kayıt şimdiki döneme yazılır).")
            .Produces<LedgerEntryIdResult>();

        g.MapPost("opening-balances/import/preview", async (IDispatcher d, IFormFile file, IOptions<ExcelLimits> limits, CancellationToken ct) =>
            {
                var (name, bytes) = await HouseholdsModule.ReadUpload(file, limits.Value, ct);
                return await d.Query(new PreviewOpeningBalanceImportQuery(name, bytes), ct);
            })
            .DisableAntiforgery()
            .WithName("PreviewOpeningBalanceImport").WithSummary("Açılış bakiyesi Excel önizlemesi (üye no + 'Önceki Dönem Devir Borcu'). Veri yazmaz.")
            .Accepts<IFormFile>("multipart/form-data").Produces<OpeningBalancePreviewDto>();

        g.MapPost("opening-balances/import/apply", async (IDispatcher d, IFormFile file, [FromForm] string expectedSha256, IOptions<ExcelLimits> limits, CancellationToken ct) =>
            {
                var (name, bytes) = await HouseholdsModule.ReadUpload(file, limits.Value, ct);
                return await d.Send(new ApplyOpeningBalanceImportCommand(name, bytes, expectedSha256), ct);
            })
            .DisableAntiforgery()
            .WithName("ApplyOpeningBalanceImport").WithSummary("Açılış bakiyelerini deftere yazar (hepsi ya da hiçbiri; aynı hane için tekrar aktarım engellenir).")
            .Accepts<IFormFile>("multipart/form-data").Produces<OpeningBalanceResultDto>();

        return app;
    }
}
