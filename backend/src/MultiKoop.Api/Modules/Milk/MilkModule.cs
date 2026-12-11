using Microsoft.AspNetCore.Mvc;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Modules.Milk.Domain;
using MultiKoop.Api.Modules.Milk.Features;
using MultiKoop.Api.Modules.Milk.Services;

namespace MultiKoop.Api.Modules.Milk;

public sealed record RecordMilkRequest(
    Guid ClientId, Guid HouseholdId, DateOnly CollectionDate, MilkSession Session, decimal Kg,
    DateTimeOffset? MeasuredAt, MilkSource Source, string? DeviceReadingId);
public sealed record RecordMilkBatchRequest(IReadOnlyList<RecordMilkItem> Items);
public sealed record CorrectMilkRecordRequest(decimal NewKg, string Reason);
public sealed record CreateMilkRouteRequest(string Name);
public sealed record UpdateMilkRouteRequest(string Name, bool IsActive);
public sealed record SetMilkRouteHouseholdsRequest(IReadOnlyList<Guid> HouseholdIds, bool MoveFromOtherRoutes);
public sealed record SetMilkRouteCollectorsRequest(IReadOnlyList<Guid> UserIds);
public sealed record ExportMilkReconciliationRequest(Guid PeriodId);

public static class MilkModule
{
    public static IServiceCollection AddMilkModule(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.Configure<MilkOptions>(configuration.GetSection(MilkOptions.Section));
        services.AddScoped<IMilkRecorder, MilkRecorder>();
        services.AddScoped<IMilkNotifier, MilkNotifier>();
        // Ölçüm cihazı: gerçek cihaz bağlanana kadar yalnızca Development/Testing'de sahte uygulama; aksi halde "cihaz yok" (elle giriş).
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing")) services.AddScoped<IMilkReadingSource, MockMilkReadingSource>();
        else services.AddScoped<IMilkReadingSource, UnavailableMilkReadingSource>();
        return services;
    }

    public static IEndpointRouteBuilder MapMilkEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/milk").WithTags("Süt Takip").RequireAuthorization();

        g.MapPost("records", (IDispatcher d, RecordMilkRequest r, CancellationToken ct) =>
                d.Send(new RecordMilkCommand(r.ClientId, r.HouseholdId, r.CollectionDate, r.Session, r.Kg, r.MeasuredAt, r.Source, r.DeviceReadingId), ct))
            .WithName("RecordMilk")
            .WithSummary("Süt kaydı girer (hane + gün + sağım başına tek kayıt; istemci UUID'siyle idempotent: aynı UUID + aynı veri 200 alreadyExisted, farklı veri/hücre dolu 409).")
            .Produces<RecordMilkResultDto>();

        g.MapPost("records/batch", (IDispatcher d, RecordMilkBatchRequest r, CancellationToken ct) => d.Send(new RecordMilkBatchCommand(r.Items), ct))
            .WithName("RecordMilkBatch")
            .WithSummary("Offline eşitleme: birden çok süt kaydı; her kayıt ayrı sonuçlanır (Created/AlreadyExisted/Conflict/Error), kısmi başarı mümkündür.")
            .Produces<MilkBatchResultDto>();

        g.MapPost("records/{id:guid}/correct", (IDispatcher d, Guid id, CorrectMilkRecordRequest r, CancellationToken ct) =>
                d.Send(new CorrectMilkRecordCommand(id, r.NewKg, r.Reason), ct))
            .WithName("CorrectMilkRecord")
            .WithSummary("Süt kaydını düzeltir (gerekçe zorunlu; toplayıcı yalnızca kendi kaydını ve kaydı girdiği gün, muhasebe dönem kilitlenene kadar). Cari hesapta ters kayıt + yeni kayıt yazılır.")
            .Produces<MilkRecordDto>();

        g.MapGet("records/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetMilkRecordQuery(id), ct))
            .WithName("GetMilkRecord").WithSummary("Süt kaydı ayrıntısı ve düzeltme geçmişi (çiftçi yalnızca kendi hanesini görür).").Produces<MilkRecordDetailDto>();

        g.MapGet("records", (IDispatcher d, DateOnly? date, MilkSession? session, Guid? routeId, string? search, bool? offRouteOnly, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListDailyMilkQuery(date, session, routeId, search, offRouteOnly, page ?? 1, pageSize ?? 50), ct))
            .WithName("ListDailyMilk").WithSummary("Günlük toplama listesi (tarih, sağım, güzergah süzgeçli) ve toplamlar. Tutar içermez.").Produces<DailyMilkListDto>();

        g.MapGet("households/{householdId:guid}/report", (IDispatcher d, Guid householdId, DateOnly? from, DateOnly? to, CancellationToken ct) =>
                d.Query(new GetHouseholdMilkReportQuery(householdId, from, to), ct))
            .WithName("GetHouseholdMilkReport")
            .WithSummary("Hane bazında süt raporu (tarih aralığı; günlük sabah/akşam, toplam kg; tutar yalnızca cari hesabı görebilene). Çiftçi yalnızca kendi hanesini görür.")
            .Produces<MilkHouseholdReportDto>();

        g.MapGet("device-reading", (IDispatcher d, Guid householdId, MilkSession session, CancellationToken ct) => d.Query(new ReadMilkDeviceQuery(householdId, session), ct))
            .WithName("ReadMilkDevice").WithSummary("Ölçüm cihazının son okuması (geliştirmede sahte cihaz; Production'da cihaz yoksa 503 device_unavailable).").Produces<MilkDeviceReadingDto>();

        g.MapGet("my-route", (IDispatcher d, DateOnly? date, CancellationToken ct) => d.Query(new GetMyMilkRouteQuery(date), ct))
            .WithName("GetMyMilkRoute").WithSummary("Toplayıcının bugünkü listesi: güzergah hanelerini sıralı, her hane için sabah/akşam kaydı var mı. Yalnızca üye no, ad ve sıra.")
            .Produces<MyRouteListDto>();

        g.MapGet("collector-package", (IDispatcher d, CancellationToken ct) => d.Query(new GetMilkCollectorPackageQuery(), ct))
            .WithName("GetMilkCollectorPackage")
            .WithSummary("Toplayıcı paketi (internetsiz toplama): çağıranın aktif güzergahları, tüm aktif haneler (yalnızca üye no + ad) ve son maxBackdateDays günün süt kayıtları. Tutar/fiyat/TC/telefon yok.")
            .Produces<MilkCollectorPackageDto>();

        // Güzergah yönetimi (muhasebe)
        g.MapGet("routes/options", (IDispatcher d, CancellationToken ct) => d.Query(new ListMilkRouteOptionsQuery(), ct))
            .WithName("ListMilkRouteOptions").WithSummary("Güzergah seçenekleri (yalnızca id, ad, aktif; süzgeç için).").Produces<IReadOnlyList<MilkRouteOptionDto>>();
        g.MapGet("routes", (IDispatcher d, CancellationToken ct) => d.Query(new ListMilkRoutesQuery(), ct))
            .WithName("ListMilkRoutes").WithSummary("Güzergah listesi (muhasebe).").Produces<IReadOnlyList<RouteSummaryDto>>();
        g.MapGet("routes/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetMilkRouteQuery(id), ct))
            .WithName("GetMilkRoute").WithSummary("Güzergah ayrıntısı: sıralı haneler ve toplayıcılar.").Produces<RouteDetailDto>();
        g.MapPost("routes", async (IDispatcher d, CreateMilkRouteRequest r, CancellationToken ct) =>
            {
                var result = await d.Send(new CreateMilkRouteCommand(r.Name), ct);
                return Results.Created($"/api/milk/routes/{result.Id}", result);
            })
            .WithName("CreateMilkRoute").WithSummary("Güzergah oluşturur.").Produces<RouteIdResult>(StatusCodes.Status201Created);
        g.MapPut("routes/{id:guid}", (IDispatcher d, Guid id, UpdateMilkRouteRequest r, CancellationToken ct) => d.Send(new UpdateMilkRouteCommand(id, r.Name, r.IsActive), ct))
            .WithName("UpdateMilkRoute").WithSummary("Güzergah adını değiştirir / pasifleştirir.").Produces<RouteIdResult>();
        g.MapPut("routes/{id:guid}/households", (IDispatcher d, Guid id, SetMilkRouteHouseholdsRequest r, CancellationToken ct) =>
                d.Send(new SetMilkRouteHouseholdsCommand(id, r.HouseholdIds, r.MoveFromOtherRoutes), ct))
            .WithName("SetMilkRouteHouseholds")
            .WithSummary("Güzergahın hane listesini sıralı olarak yazar (liste tamamdır; bir hane en çok bir güzergahta; başka güzergahtakiler moveFromOtherRoutes ile taşınır).")
            .Produces<RouteDetailDto>();
        g.MapPut("routes/{id:guid}/collectors", (IDispatcher d, Guid id, SetMilkRouteCollectorsRequest r, CancellationToken ct) =>
                d.Send(new SetMilkRouteCollectorsCommand(id, r.UserIds), ct))
            .WithName("SetMilkRouteCollectors").WithSummary("Güzergaha toplayıcı atar (liste tamamdır).").Produces<RouteDetailDto>();
        g.MapGet("collectors", (IDispatcher d, CancellationToken ct) => d.Query(new ListMilkCollectorsQuery(), ct))
            .WithName("ListMilkCollectors").WithSummary("Toplayıcı olarak atanabilecek kullanıcılar.").Produces<IReadOnlyList<RouteCollectorDto>>();
        g.MapGet("route-assignments", (IDispatcher d, string? search, bool? unassignedOnly, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListRouteAssignmentsQuery(search, unassignedOnly, page ?? 1, pageSize ?? 50), ct))
            .WithName("ListMilkRouteAssignments").WithSummary("Aktif hanelerin güzergah atama durumu (atamasızlar süzgeci).").Produces<PagedResult<HouseholdRouteAssignmentDto>>();

        // Mutabakat (mali izinli)
        g.MapGet("reconciliation", (IDispatcher d, Guid periodId, string? search, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new GetMilkReconciliationQuery(periodId, search, page ?? 1, pageSize ?? 50), ct))
            .WithName("GetMilkReconciliation")
            .WithSummary("Mutabakat raporu: dönem bazında hane başına toplam kg, süt alacağı, kesintiler, hakediş (muhasebe + yönetim kurulu).").Produces<MilkReconciliationDto>();
        g.MapPost("reconciliation/export", async (IDispatcher d, ExportMilkReconciliationRequest r, CancellationToken ct) =>
            {
                var file = await d.Send(new ExportMilkReconciliationCommand(r.PeriodId), ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("ExportMilkReconciliation")
            .WithSummary("Mutabakat raporunu Excel (.xlsx) olarak indirir (mali veri çıkışı olduğundan POST ve audit'li).")
            .Produces<byte[]>(StatusCodes.Status200OK, ExportMilkReconciliationHandler.ContentType);

        return app;
    }
}
