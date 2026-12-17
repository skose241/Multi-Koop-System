using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Modules.Reservations.Domain;
using MultiKoop.Api.Modules.Reservations.Features;
using MultiKoop.Api.Modules.Reservations.Services;

namespace MultiKoop.Api.Modules.Reservations;

public sealed record CreateWaterPoolRequest(string Name);
public sealed record UpdateWaterPoolRequest(string Name, bool IsActive);
public sealed record SetPoolWaterStatusRequest(PoolWaterStatus Status, string? Note);
public sealed record CreateReservationResourceRequest(ResourceKind Kind, string Name, Guid? PoolId, decimal? MaxHours, int? MinGapHours, string? Note);
public sealed record UpdateReservationResourceRequest(string Name, bool IsActive, Guid? PoolId, decimal? MaxHours, int? MinGapHours, string? Note);
public sealed record SetReservationSettingsRequest(decimal WaterMaxHours, int WaterMinGapHours, int HorizonDays, int FarmerCancelHoursBefore, int? MachineMaxOpenRequests = null);
public sealed record CreateReservationRequest(Guid? ClientId, Guid ResourceId, DateTimeOffset StartAt, DateTimeOffset EndAt, Guid? HouseholdId, string? OverrideReason, string? Note);
public sealed record ApproveReservationRequest(DateTimeOffset? StartAt, DateTimeOffset? EndAt, Guid? ResourceId, Guid? OperatorUserId, string? OverrideReason, string? Note);
public sealed record RejectReservationRequest(string Reason);
public sealed record CancelReservationRequest(string? Reason);
public sealed record ChangeReservationOperatorRequest(Guid OperatorUserId);
public sealed record CompleteReservationRequest(DateTimeOffset ActualStartAt, decimal ActualHours);
public sealed record MarkReservationNotUsedRequest(string? Reason);
public sealed record CorrectReservationUsageRequest(DateTimeOffset ActualStartAt, decimal ActualHours, string Reason);

/// <summary>
/// Rezervasyon motoru (Faz 8): su (kuyu) ve makine ortak kaynak rezervasyonu. Çakışma PostgreSQL tstzrange + exclusion constraint ile DB'de engellenir; talep -> onay/red/iptal,
/// süre dolumu işçisi, gerçekleşen kullanımın cari hesaba yazılması (saat x ücret). Bkz. docs/roller-ve-izinler.md "Faz 8 notları".
/// </summary>
public static class ReservationsModule
{
    public static IServiceCollection AddReservationsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ReservationOptions>(configuration.GetSection(ReservationOptions.Section));
        services.AddScoped<IReservationExpiryProcessor, ReservationExpiryProcessor>();
        services.AddHostedService<ReservationExpiryWorker>();
        return services;
    }

    public static IEndpointRouteBuilder MapReservationsEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/reservations").WithTags("Rezervasyon").RequireAuthorization();

        // ---- Tanımlar (yönetim kurulu: Reservations.Rules.Manage) ----
        g.MapGet("pools", (IDispatcher d, bool? includeInactive, CancellationToken ct) => d.Query(new ListWaterPoolsQuery(includeInactive ?? false), ct))
            .WithName("ListWaterPools").WithSummary("Havuzlar ve güncel su durumları (Yeterli/Az/Yok).").Produces<IReadOnlyList<WaterPoolDto>>();

        g.MapPost("pools", async (IDispatcher d, CreateWaterPoolRequest r, CancellationToken ct) => Results.Created("/api/reservations/pools", await d.Send(new CreateWaterPoolCommand(r.Name), ct)))
            .WithName("CreateWaterPool").WithSummary("Havuz tanımlar (yönetim kurulu). Silinmez, pasifleştirilir.").Produces<WaterPoolDto>(StatusCodes.Status201Created);

        g.MapPut("pools/{id:guid}", (IDispatcher d, Guid id, UpdateWaterPoolRequest r, CancellationToken ct) => d.Send(new UpdateWaterPoolCommand(id, r.Name, r.IsActive), ct))
            .WithName("UpdateWaterPool").WithSummary("Havuzu düzenler / pasifleştirir (yönetim kurulu).").Produces<WaterPoolDto>();

        g.MapPost("pools/{id:guid}/status", (IDispatcher d, Guid id, SetPoolWaterStatusRequest r, CancellationToken ct) => d.Send(new SetPoolWaterStatusCommand(id, r.Status, r.Note), ct))
            .WithName("SetPoolWaterStatus")
            .WithSummary("Havuz su durumunu girer (sucu: Water.Approve): Sufficient/Low/None; kim, ne zaman, not geçmişe yazılır. None iken o havuzun kuyularına yeni talep ve onay 409 water_unavailable; önceden onaylılar kendiliğinden iptal olmaz.")
            .Produces<WaterPoolDto>();

        g.MapGet("pools/{id:guid}/status-history", (IDispatcher d, Guid id, int? page, int? pageSize, CancellationToken ct) => d.Query(new ListPoolStatusHistoryQuery(id, page ?? 1, pageSize ?? 50), ct))
            .WithName("ListPoolStatusHistory").WithSummary("Havuz su durumu geçmişi (en yeni önce).").Produces<PagedResult<PoolStatusChangeDto>>();

        g.MapGet("pools/{id:guid}/affected-reservations", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new ListAffectedReservationsQuery(id), ct))
            .WithName("ListAffectedReservations")
            .WithSummary("Havuzun kuyularındaki, henüz bitmemiş onaylı/bekleyen rezervasyonlar (havuzda su yokken sucu bunları arar; sistem kendiliğinden iptal etmez).")
            .Produces<IReadOnlyList<ReservationDto>>();

        g.MapGet("resources", (IDispatcher d, ResourceKind? kind, bool? includeInactive, CancellationToken ct) => d.Query(new ListReservationResourcesQuery(kind, includeInactive ?? false), ct))
            .WithName("ListReservationResources")
            .WithSummary("Kuyu/makine listesi (çiftçiye uygun: havuz durumu, geçerli saat ücreti, geçerli sınırlar). Kullanıcı yalnızca izni olan türleri görür; pasifler yalnızca onaylayan/yönetici için includeInactive ile.")
            .Produces<IReadOnlyList<ReservationResourceDto>>();

        g.MapPost("resources", async (IDispatcher d, CreateReservationResourceRequest r, CancellationToken ct) =>
                Results.Created("/api/reservations/resources", await d.Send(new CreateReservationResourceCommand(r.Kind, r.Name, r.PoolId, r.MaxHours, r.MinGapHours, r.Note), ct)))
            .WithName("CreateReservationResource")
            .WithSummary("Kuyu (havuza bağlı) ya da makine tanımlar (yönetim kurulu). Makine için kendi saat fiyat kalemi açılır; makine üst sınır/ara süresi isteğe bağlıdır (boşsa sınır yok).")
            .Produces<ReservationResourceDto>(StatusCodes.Status201Created);

        g.MapPut("resources/{id:guid}", (IDispatcher d, Guid id, UpdateReservationResourceRequest r, CancellationToken ct) =>
                d.Send(new UpdateReservationResourceCommand(id, r.Name, r.IsActive, r.PoolId, r.MaxHours, r.MinGapHours, r.Note), ct))
            .WithName("UpdateReservationResource").WithSummary("Kuyu/makine düzenler ve pasifleştirir (yönetim kurulu). Silinmez; pasif kaynağa yeni talep alınmaz.").Produces<ReservationResourceDto>();

        g.MapGet("settings", (IDispatcher d, CancellationToken ct) => d.Query(new GetReservationSettingsQuery(), ct))
            .WithName("GetReservationSettings").WithSummary("Su üst sınırı, iki rezervasyon arası süre, ileri tarih penceresi ve çiftçi iptal süresi ayarları.").Produces<ReservationSettingsDto>();

        g.MapPut("settings", (IDispatcher d, SetReservationSettingsRequest r, CancellationToken ct) =>
                d.Send(new SetReservationSettingsCommand(r.WaterMaxHours, r.WaterMinGapHours, r.HorizonDays, r.FarmerCancelHoursBefore, r.MachineMaxOpenRequests), ct))
            .WithName("SetReservationSettings")
            .WithSummary("Su sınırlarını ve rezervasyon penceresini belirler (yönetim kurulu). waterMinGapHours saat cinsindendir (10 gün = 240).").Produces<ReservationSettingsDto>();

        // ---- Müsaitlik / takvim / operatörler ----
        g.MapGet("availability", (IDispatcher d, Guid resourceId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct) => d.Query(new GetAvailabilityQuery(resourceId, from, to), ct))
            .WithName("GetReservationAvailability")
            .WithSummary("Kaynağın dolu aralıkları (en çok 62 gün). Yalnızca 'dolu': hane/kişi/durum/kimlik yok; çağıranın kendi hanesinin aralıkları isMine ile işaretlenir.")
            .Produces<AvailabilityDto>();

        g.MapGet("calendar", (IDispatcher d, ResourceKind? kind, Guid? resourceId, DateTimeOffset from, DateTimeOffset to, bool? includeClosed, CancellationToken ct) =>
                d.Query(new GetReservationCalendarQuery(kind, resourceId, from, to, includeClosed ?? false), ct))
            .WithName("GetReservationCalendar").WithSummary("Personel takvimi: hane bilgisiyle rezervasyonlar (en çok 62 gün, 500 kayıt).").Produces<IReadOnlyList<ReservationDto>>();

        g.MapGet("machine-operators", (IDispatcher d, DateTimeOffset? startAt, DateTimeOffset? endAt, Guid? exceptReservationId, CancellationToken ct) =>
                d.Query(new ListMachineOperatorsQuery(startAt, endAt, exceptReservationId), ct))
            .WithName("ListMachineOperators").WithSummary("Operatör seçim listesi: makine onay izni olan aktif kullanıcılar; saat verilirse meşgul olanlar işaretlenir.").Produces<IReadOnlyList<MachineOperatorDto>>();

        // ---- Talepler ----
        g.MapPost("requests", (IDispatcher d, CreateReservationRequest r, CancellationToken ct) =>
                d.Send(new CreateReservationCommand(r.ClientId, r.ResourceId, r.StartAt, r.EndAt, r.HouseholdId, r.OverrideReason, r.Note), ct))
            .WithName("CreateReservation")
            .WithSummary("Rezervasyon talebi açar. householdId yok: çiftçi yolu (kendi hanesi; sınır aşılamaz). householdId var: personel yolu (aktif hane adına; sınır yalnızca overrideReason ile aşılır ve işaretlenir). Çakışma 409 reservation_conflict; sınır 409 reservation_max_duration/reservation_min_gap (canOverride); saat 400 reservation_invalid_time; havuzda su yok 409 water_unavailable. clientId ile idempotent.")
            .Produces<CreateReservationResultDto>();

        g.MapGet("requests", (IDispatcher d, ReservationStatus? status, ResourceKind? kind, Guid? resourceId, Guid? householdId, DateOnly? from, DateOnly? to, bool? exceededOnly, bool? selfApprovedOnly, bool? pendingOnly, bool? usageDueOnly, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListReservationsQuery(status, kind, resourceId, householdId, from, to, exceededOnly, selfApprovedOnly, pendingOnly, usageDueOnly, page ?? 1, pageSize ?? 50), ct))
            .WithName("ListReservations")
            .WithSummary("Personel listesi (durum, tür, kaynak, hane, tarih, sınır aşıldı, kendi talebini onayladı, onay bekleyenler, usageDueOnly = saati girilecek işler (en eski önce) süzgeçleri; sayfalı).").Produces<PagedResult<ReservationDto>>();

        g.MapGet("requests/mine", (IDispatcher d, ResourceKind? kind, ReservationStatus? status, bool? upcomingOnly, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListMyReservationsQuery(kind, status, upcomingOnly, page ?? 1, pageSize ?? 50), ct))
            .WithName("ListMyReservations").WithSummary("Çiftçinin kendi hanesinin rezervasyonları (su + makine).").Produces<PagedResult<ReservationDto>>();

        g.MapGet("requests/{id:guid}", (IDispatcher d, Guid id, CancellationToken ct) => d.Query(new GetReservationQuery(id), ct))
            .WithName("GetReservation").WithSummary("Rezervasyon ayrıntısı (personel hepsini, çiftçi yalnızca kendi hanesininkini); personele düzeltme geçmişi de döner.").Produces<ReservationDetailDto>();

        g.MapPost("requests/{id:guid}/approve", (IDispatcher d, Guid id, ApproveReservationRequest r, CancellationToken ct) =>
                d.Send(new ApproveReservationCommand(id, r.StartAt, r.EndAt, r.ResourceId, r.OperatorUserId, r.OverrideReason, r.Note), ct))
            .WithName("ApproveReservation")
            .WithSummary("Onaylar; saat/kaynak değiştirilerek onaylanabilir (ilk istenen saklanır). Makinede operatorUserId zorunlu. Süresi düşmüş talep 409 reservation_expired; kendi talebini onaylamak işaretlenir. Haneye bildirim gider.")
            .Produces<ReservationDto>();

        g.MapPost("requests/{id:guid}/reject", (IDispatcher d, Guid id, RejectReservationRequest r, CancellationToken ct) => d.Send(new RejectReservationCommand(id, r.Reason), ct))
            .WithName("RejectReservation").WithSummary("Reddeder (gerekçe zorunlu; SMS/push'ta yazmaz). Haneye bildirim gider.").Produces<ReservationDto>();

        g.MapPost("requests/{id:guid}/cancel", (IDispatcher d, Guid id, CancelReservationRequest r, CancellationToken ct) => d.Send(new CancelReservationCommand(id, r.Reason), ct))
            .WithName("CancelReservation")
            .WithSummary("İptal eder. Çiftçi: beklemedekini her zaman, onaylıyı başlangıca ayardaki saatten fazla varken gerekçesiz (aksi 409 reservation_cancel_window). Çalışan: onaylıyı/beklemediyi gerekçeyle her zaman.")
            .Produces<ReservationDto>();

        g.MapPost("requests/{id:guid}/operator", (IDispatcher d, Guid id, ChangeReservationOperatorRequest r, CancellationToken ct) => d.Send(new ChangeReservationOperatorCommand(id, r.OperatorUserId), ct))
            .WithName("ChangeReservationOperator").WithSummary("Onaylı makine işinin operatörünü değiştirir (operatör çakışması 409 operator_conflict).").Produces<ReservationDto>();

        g.MapPost("requests/{id:guid}/complete", (IDispatcher d, Guid id, CompleteReservationRequest r, CancellationToken ct) => d.Send(new CompleteReservationCommand(id, r.ActualStartAt, r.ActualHours), ct))
            .WithName("CompleteReservation")
            .WithSummary("Gerçek kullanımı girer (başlangıç + süre, yarım saat adımı); cari hesaba borç (saat x kullanım gününün ücreti) aynı işlemde yazılır. Rezervasyon başlamadan/bitiş gelecekteyken girilemez. Fiyat yoksa 409 price_not_defined; dönem kapalıysa 409 period_closed.")
            .Produces<ReservationDto>();

        g.MapPost("requests/{id:guid}/mark-unused", (IDispatcher d, Guid id, MarkReservationNotUsedRequest r, CancellationToken ct) => d.Send(new MarkReservationNotUsedCommand(id, r.Reason), ct))
            .WithName("MarkReservationNotUsed")
            .WithSummary("Kullanılmadı işaretler (başlangıçtan sonra; borç yazmaz). Tamamlanmış kayıt için geri alma: gerekçe zorunlu, ters cari kayıt yazılır.").Produces<ReservationDto>();

        g.MapPost("requests/{id:guid}/correct", (IDispatcher d, Guid id, CorrectReservationUsageRequest r, CancellationToken ct) => d.Send(new CorrectReservationUsageCommand(id, r.ActualStartAt, r.ActualHours, r.Reason), ct))
            .WithName("CorrectReservationUsage")
            .WithSummary("Tamamlanmış kullanımı düzeltir (gerekçe zorunlu): ters cari kayıt + yeni kayıt; eski değer ve düzelten saklanır.").Produces<ReservationDto>();

        return app;
    }
}
