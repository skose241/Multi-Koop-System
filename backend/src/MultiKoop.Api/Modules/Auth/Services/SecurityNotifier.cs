using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.Api.Modules.Auth.Services;

/// <summary>Güvenlik olayı audit işlem adları (hepsi <c>TechnicalOperations</c> içinde: sistem sahibi görebilir).</summary>
public static class SecurityEvents
{
    public const string LockApplied = "LoginLockApplied";
    public const string PinInvalidated = "PinInvalidated";
    public const string TokenTheftDetected = "TokenTheftDetected";
    public const string DeviceDemoted = "DeviceDemoted";
    public static readonly string[] All = [LockApplied, PinInvalidated, TokenTheftDetected, DeviceDemoted];
}

/// <summary>
/// Güvenlik uyarılarını hesap sahibine iletir: hane SMS tercihliyse SMS (gönderim kuyruğu), değilse
/// (Uygulama tercihli hane ya da hane dışı personel) uygulama içi bildirim. SMS tercihli kişiye günde en fazla
/// <paramref name="maxAlertSmsPerPersonPerDay"/> uyarı SMS'i kuyruğa alınır (maliyet/kötüye kullanım sınırı); fazlası uygulama içi bildirim olarak
/// kalır (kaybolmaz). İçerikte kişisel veri yoktur. SaveChanges çağırmaz.
/// </summary>
public sealed class SecurityNotifier(AppDbContext db, TimeProvider time, int maxAlertSmsPerPersonPerDay = 1)
{
    public const string UnrecognizedDeviceBody = "Hesabınıza tanınmayan bir cihazdan hatalı giriş denemesi yapıldı. Siz değilseniz yönetimle iletişime geçin.";
    public const string PinInvalidatedBody = "Çok sayıda hatalı deneme nedeniyle PIN'iniz geçersiz kılındı. Giriş için 'PIN'imi unuttum' ile yeni PIN belirleyin.";
    public const string TheftBody = "Oturumunuzla ilgili şüpheli bir kullanım tespit edildi; tüm oturumlarınız kapatıldı. Yeniden giriş yapın.";

    public async Task Notify(Guid userId, Guid personId, string type, string title, string body, CancellationToken ct)
    {
        var smsChannel = await db.HouseholdResponsibles.Where(r => r.PersonId == personId && r.ValidTo == null)
            .Join(db.Households, r => r.HouseholdId, h => h.Id, (_, h) => h.NotificationChannel)
            .AnyAsync(c => c == NotificationChannel.Sms, ct);
        var now = time.GetUtcNow();
        if (smsChannel && (IsCritical(type) || !await SmsQuotaFull(personId, now, ct)))
            db.SmsOutbox.Add(new SmsOutboxItem { Id = Guid.CreateVersion7(), PersonId = personId, Type = type, Text = $"{title}: {body}", CreatedAt = now });
        else
            db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), UserId = userId, Type = type, Title = title, Body = body, CreatedAt = now });
    }

    /// <summary>Kritik uyarılar (PIN geçersiz, oturum çalınma şüphesi) günlük uyarı SMS kotasından muaftır; kendi seyreltmeleri çağıranda.</summary>
    public static bool IsCritical(string type) => type is NotificationTypes.PinInvalidated or NotificationTypes.SessionTheftSuspected;

    private async Task<bool> SmsQuotaFull(Guid personId, DateTimeOffset now, CancellationToken ct)
    {
        var since = now.AddHours(-24);
        var saved = await db.SmsOutbox.CountAsync(x => x.PersonId == personId && x.Type == NotificationTypes.UnrecognizedDeviceAttempt && x.FailedAt == null && x.CreatedAt > since, ct);
        var unsaved = db.SmsOutbox.Local.Count(x => x.PersonId == personId && x.Type == NotificationTypes.UnrecognizedDeviceAttempt && x.CreatedAt > since && db.Entry(x).State == EntityState.Added);
        return saved + unsaved >= maxAlertSmsPerPersonPerDay;
    }

    /// <summary>Aynı türdeki son uyarının zamanı (uygulama içi bildirim ya da SMS kuyruğu; seyreltme için).</summary>
    public async Task<DateTimeOffset?> LastAlertAt(Guid userId, Guid personId, string type, CancellationToken ct)
    {
        var n = await db.Notifications.Where(x => x.UserId == userId && x.Type == type).MaxAsync(x => (DateTimeOffset?)x.CreatedAt, ct);
        var s = await db.SmsOutbox.Where(x => x.PersonId == personId && x.Type == type).MaxAsync(x => (DateTimeOffset?)x.CreatedAt, ct);
        return n is null ? s : s is null ? n : n > s ? n : s;
    }

    public void AuditEvent(string operation, Guid? userId, string summary) =>
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.CreateVersion7(), OccurredAt = time.GetUtcNow(), Operation = operation, Success = true,
            Note = "sistem: güvenlik olayı",
            Details = global::System.Text.Json.JsonSerializer.Serialize(new AuditDetails { TargetUserId = userId, Summary = summary }, AuditRecorder.Json),
            Changes = "[]",
        });
}
