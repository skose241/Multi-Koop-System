using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Settlement.Features;

namespace MultiKoop.Api.Modules.Settlement;

public sealed record SetPeriodStartDayRequest(int StartDay);
public sealed record ApproveSettlementRequest(int Revision);
public sealed record RecordPayoutRequest(Guid HouseholdId, decimal Amount, LedgerPaymentMethod Method, string? Description, Guid? RequestId);

public static class SettlementModule
{
    public static IEndpointRouteBuilder MapSettlementEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/settlement").WithTags("Hakedis").RequireAuthorization();

        g.MapGet("periods", (IDispatcher d, CancellationToken ct) => d.Query(new ListPeriodsQuery(), ct))
            .WithName("ListPeriods").WithSummary("Hakediş dönemleri (yeniden eskiye) ve hakediş durumları.")
            .Produces<IReadOnlyList<PeriodListItemDto>>();

        g.MapGet("settings", (IDispatcher d, int? previewStartDay, CancellationToken ct) => d.Query(new GetPeriodSettingsQuery(previewStartDay), ct))
            .WithName("GetPeriodSettings").WithSummary("Dönem başlangıç günü ayarı ve sonraki dönemin önizlemesi; previewStartDay (1-28) verilirse sonraki dönem o günle, kaydedilmeden hesaplanır.").Produces<PeriodSettingsDto>();

        g.MapPut("settings", (IDispatcher d, SetPeriodStartDayRequest r, CancellationToken ct) => d.Send(new SetPeriodStartDayCommand(r.StartDay), ct))
            .WithName("SetPeriodStartDay").WithSummary("Dönem başlangıç gününü (1-28) belirler; yalnızca gelecekte oluşacak dönemleri etkiler (yönetim kurulu).")
            .Produces<PeriodSettingsDto>();

        g.MapGet("periods/{periodId:guid}/settlement", (IDispatcher d, Guid periodId, string? search, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new GetSettlementQuery(periodId, search, page ?? 1, pageSize ?? 50), ct))
            .WithName("GetSettlement").WithSummary("Dönemin hakediş taslağı/sonucu ve hane satırları (taslak yoksa 404).").Produces<SettlementDetailDto>();

        g.MapPost("periods/{periodId:guid}/prepare", (IDispatcher d, Guid periodId, CancellationToken ct) => d.Send(new PrepareSettlementCommand(periodId), ct))
            .WithName("PrepareSettlement").WithSummary("Hakediş taslağını hazırlar / yeniden hesaplar (muhasebe; yalnızca açık dönem).").Produces<SettlementRunDto>();

        g.MapPost("periods/{periodId:guid}/approve", (IDispatcher d, Guid periodId, ApproveSettlementRequest r, CancellationToken ct) =>
                d.Send(new ApproveSettlementCommand(periodId, r.Revision), ct))
            .WithName("ApproveSettlement")
            .WithSummary("Görülen taslak revizyonunu onaylar ve dönemi kilitler; bakiyeler sonraki döneme devredilir (yönetim kurulu).")
            .Produces<SettlementRunDto>();

        g.MapPost("payouts", (IDispatcher d, RecordPayoutRequest r, CancellationToken ct) =>
                d.Send(new RecordPayoutCommand(r.HouseholdId, r.Amount, r.Method, r.Description, r.RequestId), ct))
            .WithName("RecordPayout").WithSummary("Çiftçiye ödemeyi kaydeder (nakit/banka; kısmi ödeme mümkün; RequestId ile tekrar güvenli).")
            .Produces<PayoutResultDto>();

        return app;
    }
}
