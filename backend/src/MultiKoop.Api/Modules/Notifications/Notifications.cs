using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;

namespace MultiKoop.Api.Modules.Notifications;

/// <summary>Uygulama içi bildirim. İçerik kişisel veri taşımaz (push metni ayrıca türden üretilir: <see cref="PushText"/>).</summary>
public sealed class Notification
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

public static class NotificationTypes
{
    public const string UnrecognizedDeviceAttempt = "security.unrecognized_device_attempt";
    public const string PinInvalidated = "security.pin_invalidated";
    public const string SessionTheftSuspected = "security.session_theft_suspected";
    /// <summary>Fiyat değişimi (Faz 2): herkese; içerik kişisel veri taşımaz.</summary>
    public const string PriceChanged = "prices.changed";
    public const string PriceChangeVoided = "prices.change_voided";
    /// <summary>Süt kaydı (Faz 3): hanenin sorumlusuna; yalnızca miktar (hanenin kendi bilgisi), kişisel veri yok.</summary>
    public const string MilkRecorded = "milk.recorded";
    public const string MilkCorrected = "milk.corrected";
    /// <summary>Veteriner kontrol hatırlatması (Faz 4): hanenin sorumlusuna; genel metin (küpe no dahil kişisel veri yok).</summary>
    public const string VetReminder = "vet.reminder";
    /// <summary>Avans sonuç bildirimleri (Faz 6): hanenin sorumlusuna, hane kanal tercihine göre (uygulama içi / SMS). Push metninde tutar ve kişisel veri yoktur.</summary>
    public const string AdvanceApproved = "advance.approved";
    public const string AdvanceRejected = "advance.rejected";
    public const string AdvanceExpired = "advance.expired";
    public const string AdvanceCancelled = "advance.cancelled";
    /// <summary>Rezervasyon sonuç bildirimleri (Faz 8): hanenin sorumlusuna, hane kanal tercihine göre. Push metninde saat/kaynak/gerekçe yoktur.</summary>
    public const string ReservationApproved = "reservation.approved";
    public const string ReservationRejected = "reservation.rejected";
    public const string ReservationCancelled = "reservation.cancelled";
    public const string ReservationExpired = "reservation.expired";
    /// <summary>Atanan / işten alınan operatöre uygulama içi bildirim (hane bilgisi yok).</summary>
    public const string ReservationOperatorAssigned = "reservation.operator_assigned";
    public const string ReservationOperatorReleased = "reservation.operator_released";
}

public sealed record NotificationDto(Guid Id, string Type, string Title, string Body, DateTimeOffset CreatedAt, bool IsRead);
public sealed record NotificationsResult(IReadOnlyList<NotificationDto> Items, int Page, int PageSize, int TotalCount, int UnreadCount);
public sealed record NotificationReadResult(int MarkedCount);

/// <summary>Kendi bildirimlerim (en yeni önce).</summary>
[AuthenticatedOnly]
public sealed record ListMyNotificationsQuery(bool UnreadOnly, int Page = 1, int PageSize = 20) : IQuery<NotificationsResult>;

internal sealed class ListMyNotificationsHandler(AppDbContext db, ICurrentUser me) : IQueryHandler<ListMyNotificationsQuery, NotificationsResult>
{
    public async Task<NotificationsResult> Handle(ListMyNotificationsQuery q, CancellationToken ct)
    {
        var userId = me.UserId!.Value;
        var all = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        var query = q.UnreadOnly ? all.Where(n => n.ReadAt == null) : all;
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var unread = await all.CountAsync(n => n.ReadAt == null, ct);
        var rows = await query.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new NotificationsResult(rows.Select(n => new NotificationDto(n.Id, n.Type, n.Title, n.Body, n.CreatedAt, n.ReadAt != null)).ToList(),
            page, size, total, unread);
    }
}

/// <summary>Bildirimi okundu işaretler (yalnızca kendi bildirimi; başkasınınki 404).</summary>
[AuthenticatedOnly]
public sealed record MarkNotificationReadCommand(Guid Id) : ICommand<NotificationReadResult>;

internal sealed class MarkNotificationReadHandler(AppDbContext db, ICurrentUser me, TimeProvider time) : ICommandHandler<MarkNotificationReadCommand, NotificationReadResult>
{
    public async Task<NotificationReadResult> Handle(MarkNotificationReadCommand c, CancellationToken ct)
    {
        var userId = me.UserId!.Value;
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == c.Id && x.UserId == userId, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Bildirim bulunamadı.", StatusCodes.Status404NotFound);
        if (n.ReadAt is not null) return new NotificationReadResult(0);
        n.ReadAt = time.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return new NotificationReadResult(1);
    }
}

[AuthenticatedOnly]
public sealed record MarkAllNotificationsReadCommand : ICommand<NotificationReadResult>;

internal sealed class MarkAllNotificationsReadHandler(AppDbContext db, ICurrentUser me, TimeProvider time) : ICommandHandler<MarkAllNotificationsReadCommand, NotificationReadResult>
{
    public async Task<NotificationReadResult> Handle(MarkAllNotificationsReadCommand c, CancellationToken ct)
    {
        var userId = me.UserId!.Value;
        var unread = await db.Notifications.Where(n => n.UserId == userId && n.ReadAt == null).ToListAsync(ct);
        var now = time.GetUtcNow();
        foreach (var n in unread) n.ReadAt = now;
        await db.SaveChangesAsync(ct);
        return new NotificationReadResult(unread.Count);
    }
}

public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PushOptions>(configuration.GetSection(PushOptions.Section));
        services.AddHttpClient<IPushSender, ExpoPushSender>(c => c.Timeout = TimeSpan.FromSeconds(15));
        services.AddScoped<IPushProcessor, PushProcessor>();
        services.AddScoped<IHouseholdNotifier, HouseholdNotifier>();
        services.AddHostedService<PushBackgroundWorker>();
        return services;
    }

    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/notifications").WithTags("Bildirimler").RequireAuthorization();
        g.MapGet("", (IDispatcher d, bool? unreadOnly, int? page, int? pageSize, CancellationToken ct) =>
                d.Query(new ListMyNotificationsQuery(unreadOnly ?? false, page ?? 1, pageSize ?? 20), ct))
            .WithName("ListMyNotifications").WithSummary("Kendi uygulama içi bildirimlerim (en yeni önce).").Produces<NotificationsResult>();
        g.MapPost("{id:guid}/read", (IDispatcher d, Guid id, CancellationToken ct) => d.Send(new MarkNotificationReadCommand(id), ct))
            .WithName("MarkNotificationRead").WithSummary("Bildirimi okundu işaretler.").Produces<NotificationReadResult>();
        g.MapPost("read-all", (IDispatcher d, CancellationToken ct) => d.Send(new MarkAllNotificationsReadCommand(), ct))
            .WithName("MarkAllNotificationsRead").WithSummary("Tüm bildirimlerimi okundu işaretler.").Produces<NotificationReadResult>();
        g.MapPost("push-device", (IDispatcher d, RegisterPushDeviceRequest r, CancellationToken ct) =>
                d.Send(new RegisterPushDeviceCommand(r.PushToken, r.DeviceToken), ct))
            .WithName("RegisterPushDevice").WithSummary("Bu telefonu push bildirimi için kaydeder (yalnızca mobil; tekrar çağrılabilir).").Produces<RegisterPushDeviceResult>();
        return app;
    }
}
