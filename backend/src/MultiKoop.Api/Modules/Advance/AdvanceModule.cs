using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Modules.Advance.Domain;
using MultiKoop.Api.Modules.Advance.Features;
using MultiKoop.Api.Modules.Advance.Services;

namespace MultiKoop.Api.Modules.Advance;

public sealed record RequestAdvanceRequest(Guid? ClientId, Guid? HouseholdId, decimal Amount, string? Note);
public sealed record ApproveAdvanceRequest(string? Note);
public sealed record RejectAdvanceRequest(string Reason);
public sealed record CancelAdvanceRequest(string? Reason);
public sealed record PayAdvanceRequest(Guid? ClientRequestId);
public sealed record ReverseAdvancePaymentRequest(string Reason);
public sealed record SetAdvanceExpiryDaysRequest(int ExpiryDays);

/// <summary>
/// Avans (Faz 6): talep -> onay/red -> kasiyer ödemesi ayrı durumlardır; cari hesaba yalnızca ödemede yazılır. Onaylanıp süresi içinde ödenmeyen avans
/// arka plan işiyle otomatik iptal olur.
/// </summary>
public static class AdvanceModule
{
    public static IServiceCollection AddAdvanceModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AdvanceOptions>(configuration.GetSection(AdvanceOptions.Section));
        services.AddScoped<IAdvanceExpiryProcessor, AdvanceExpiryProcessor>();
        services.AddHostedService<AdvanceExpiryWorker>();
        return services;
    }

    public static IEndpointRouteBuilder MapAdvanceEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/advance").WithTags("Avans").RequireAuthorization();

        g.MapPost("requests", (IDispatcher d, RequestAdvanceRequest r, CancellationToken ct) => d.Send(new RequestAdvanceCommand(r.ClientId, r.HouseholdId, r.Amount, r.Note), ct))
            .WithName("RequestAdvance")
            .WithSummary("Avans talebi açar (çiftçi kendi hanesi için; personel hane vererek çiftçi adına). Hanenin aynı anda tek açık talebi olur (409 advance_open_exists). İsteğe bağlı clientId ile idempotent.")
            .Produces<RequestAdvanceResultDto>();

        g.MapGet("requests", (IDispatcher d, AdvanceStatus? status, bool? openOnly, Guid? householdId, bool? selfApprovedOnly, DateOnly? from, DateOnly? to, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListAdvanceRequestsQuery(status, openOnly, householdId, selfApprovedOnly, from, to, page ?? 1, pageSize ?? 50), ct))
            .WithName("ListAdvanceRequests")
            .WithSummary("Avans talepleri: personel tüm talepleri (durum, hane, tarih, kendi talebini onayladı süzgeçleriyle), çiftçi yalnızca kendi hanesini görür.")
            .Produces<PagedResult<AdvanceRequestDto>>();

        g.MapGet("requests/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetAdvanceRequestQuery(id), ct))
            .WithName("GetAdvanceRequest")
            .WithSummary("Avans talebi ayrıntısı; onaylama/cari görme yetkisi olana hanenin güncel bakiyesi ve dönemin süt alacağı (karar bağlamı) da döner.")
            .Produces<AdvanceDetailDto>();

        g.MapPost("requests/{id:guid}/approve", (IDispatcher d, Guid id, ApproveAdvanceRequest r, CancellationToken ct) => d.Send(new ApproveAdvanceCommand(id, r.Note), ct))
            .WithName("ApproveAdvance")
            .WithSummary("Avansı onaylar (son ödeme anı sabitlenir; kendi talebini onaylamak işaretlenir). Çiftçiye bildirim gider.")
            .Produces<AdvanceRequestDto>();

        g.MapPost("requests/{id:guid}/reject", (IDispatcher d, Guid id, RejectAdvanceRequest r, CancellationToken ct) => d.Send(new RejectAdvanceCommand(id, r.Reason), ct))
            .WithName("RejectAdvance").WithSummary("Avansı reddeder (gerekçe zorunlu). Çiftçiye bildirim gider.").Produces<AdvanceRequestDto>();

        g.MapPost("requests/{id:guid}/cancel", (IDispatcher d, Guid id, CancelAdvanceRequest r, CancellationToken ct) => d.Send(new CancelAdvanceCommand(id, r.Reason), ct))
            .WithName("CancelAdvance")
            .WithSummary("Talebi iptal eder (talebi açan kişi ya da hanenin kendisi; yalnızca beklemede/onaylı iken). Personel iptal ettiyse çiftçiye bildirim gider.")
            .Produces<AdvanceRequestDto>();

        g.MapPost("requests/{id:guid}/pay", (IDispatcher d, Guid id, PayAdvanceRequest? r, CancellationToken ct) => d.Send(new PayAdvanceCommand(id, r?.ClientRequestId), ct))
            .WithName("PayAdvance")
            .WithSummary("Onaylı avansı kasadan öder: kasa çıkışı + cari hesap ödemesi (Nakit, kaynak Avans) aynı işlemde. Açık kasa günü yoksa 409 cash_day_not_open, bugüne ait değilse 409 cash_day_stale; süresi dolmuşsa 409 advance_expired; çift ödeme 409 advance_invalid_state (aynı clientRequestId ile aynı kasiyerin tekrarı mevcut sonucu döner).")
            .Produces<PayAdvanceResultDto>();

        g.MapPost("requests/{id:guid}/reverse-payment", (IDispatcher d, Guid id, ReverseAdvancePaymentRequest r, CancellationToken ct) => d.Send(new ReverseAdvancePaymentCommand(id, r.Reason), ct))
            .WithName("ReverseAdvancePayment")
            .WithSummary("Ödenmiş avansın ödemesini geri alır: ters cari kayıt + kasaya giriş + durum Reversed (tek işlem; açık ve bugüne ait kasa günü gerekir; gerekçe zorunlu).")
            .Produces<ReverseAdvancePaymentResultDto>();

        g.MapGet("settings", (IDispatcher d, CancellationToken ct) => d.Query(new GetAdvanceSettingsQuery(), ct))
            .WithName("GetAdvanceSettings").WithSummary("Onaylı avansın ödeme için geçerlilik süresi ayarı (gün).").Produces<AdvanceSettingsDto>();

        g.MapPut("settings", (IDispatcher d, SetAdvanceExpiryDaysRequest r, CancellationToken ct) => d.Send(new SetAdvanceExpiryDaysCommand(r.ExpiryDays), ct))
            .WithName("SetAdvanceExpiryDays")
            .WithSummary("Onaylı avansın geçerlilik süresini (1-60 gün) belirler; yalnızca sonraki onayları etkiler (yönetim kurulu: dönem başlangıç günü izniyle).")
            .Produces<AdvanceSettingsDto>();

        return app;
    }
}
