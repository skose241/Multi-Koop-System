using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Modules.Cash.Domain;
using MultiKoop.Api.Modules.Cash.Features;

namespace MultiKoop.Api.Modules.Cash;

public sealed record OpenCashDayRequest(decimal OpeningAmount, string? Note);
public sealed record CloseCashDayRequest(decimal CountedAmount, string? Note);
public sealed record RecordCashMovementRequest(Guid ClientId, CashMovementType Type, decimal Amount, string Description);

/// <summary>
/// Kasa (Faz 6): yalnızca bu sistemin nakdi (gün açılış sayımı + avans ödemeleri + elle giriş/çıkış; gün sonu sayımı farkı kaydeder).
/// Tek fiziksel kasa: aynı anda tek açık gün. Cari hesap defterine yazmaz (avans ödemesinin defter kaydını avans modülü yazar).
/// </summary>
public static class CashModule
{
    public static IServiceCollection AddCashModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<CashOptions>(configuration.GetSection(CashOptions.Section));
        return services;
    }

    public static IEndpointRouteBuilder MapCashEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/cash").WithTags("Kasa").RequireAuthorization();

        g.MapGet("current", (IDispatcher d, CancellationToken ct) => d.Query(new GetCurrentCashDayQuery(), ct))
            .WithName("GetCurrentCashDay").WithSummary("Açık kasa günü ve hareketleri (yoksa open=null) ve yeni gün için önerilen açılış tutarı.").Produces<CurrentCashDto>();

        g.MapPost("days/open", (IDispatcher d, OpenCashDayRequest r, CancellationToken ct) => d.Send(new OpenCashDayCommand(r.OpeningAmount, r.Note), ct))
            .WithName("OpenCashDay").WithSummary("Kasa gününü açar (açılış sayımı). Zaten açık gün varsa 409 cash_day_already_open.").Produces<CashDayDetailDto>();

        g.MapPost("days/{id:guid}/close", (IDispatcher d, Guid id, CloseCashDayRequest r, CancellationToken ct) => d.Send(new CloseCashDayCommand(id, r.CountedAmount, r.Note), ct))
            .WithName("CloseCashDay").WithSummary("Kasa gününü kapatır: sayılan tutar ile beklenen (açılış + girişler - çıkışlar) farkı kaydedilir; kapanan gün değiştirilemez.").Produces<CashDayDetailDto>();

        g.MapPost("movements", (IDispatcher d, RecordCashMovementRequest r, CancellationToken ct) => d.Send(new RecordCashMovementCommand(r.ClientId, r.Type, r.Amount, r.Description), ct))
            .WithName("RecordCashMovement")
            .WithSummary("Açık kasa gününe elle giriş (ManualIn) / çıkış (ManualOut) yazar; açıklama zorunlu, istemci UUID'siyle idempotent. Hareketler yalnızca eklenir.")
            .Produces<RecordCashMovementResultDto>();

        g.MapGet("days", (IDispatcher d, DateOnly? from, DateOnly? to, CashDayStatus? status, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListCashDaysQuery(from, to, status, page ?? 1, pageSize ?? 31), ct))
            .WithName("ListCashDays").WithSummary("Kasa günleri (yeniden eskiye; tarih ve durum süzgeçli) ve günlük toplamlar.").Produces<PagedResult<CashDayDto>>();

        g.MapGet("days/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetCashDayQuery(id), ct))
            .WithName("GetCashDay").WithSummary("Kasa günü raporu: özet ve tüm hareketler.").Produces<CashDayDetailDto>();

        return app;
    }
}
