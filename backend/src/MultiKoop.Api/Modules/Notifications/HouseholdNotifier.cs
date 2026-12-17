using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Auth.Domain;
using MultiKoop.Api.Modules.Auth.Services;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Modules.Notifications;

/// <summary>Bir bildirimin hangi kanaldan gittiği (test ve çağıran için).</summary>
public enum HouseholdNotifyOutcome { NoRecipient, Skipped, InApp, Sms, InAppSmsQuotaFull }

/// <summary>
/// Hane sonuç bildirimleri (avans onay/red/süre dolumu gibi): hanenin AKTİF sorumlusuna, hanenin bildirim kanalı tercihine göre gider.
/// Uygulama tercihliyse uygulama içi bildirim (push bildirimle birlikte kuyruğa girer; push metni türden üretilir, tutar/kişisel veri yoktur);
/// SMS tercihliyse SMS kuyruğuna (gönderim arka planda) yazılır. SMS günlük kişi kotasını (<c>Auth:Otp:MaxNoticeSmsPerPersonPerDay</c>) kapsar:
/// kota doluysa bildirim KAYBOLMAZ, uygulama içine düşer. İşlemi yapan kişi hanenin kendisiyse ona bildirim gitmez. SaveChanges çağırmaz.
/// </summary>
public interface IHouseholdNotifier
{
    /// <param name="smsText">SMS tercihli haneye gidecek metin (en çok 300 karakter).</param>
    /// <param name="exceptUserId">Bildirimin sahibi bu kullanıcıysa (işlemi kendisi yaptıysa) gönderilmez.</param>
    Task<HouseholdNotifyOutcome> Notify(Guid householdId, string type, string title, string body, string smsText, Guid? exceptUserId, CancellationToken ct);
}

public sealed class HouseholdNotifier(AppDbContext db, TimeProvider time, IOptions<AuthOptions> options) : IHouseholdNotifier
{
    public async Task<HouseholdNotifyOutcome> Notify(Guid householdId, string type, string title, string body, string smsText, Guid? exceptUserId, CancellationToken ct)
    {
        var recipient = await (
            from r in db.HouseholdResponsibles.AsNoTracking()
            join u in db.Users.AsNoTracking() on r.PersonId equals u.PersonId
            join h in db.Households.AsNoTracking() on r.HouseholdId equals h.Id
            where r.HouseholdId == householdId && r.ValidTo == null && u.Status != UserStatus.Inactive
            select new { UserId = u.Id, u.PersonId, Channel = h.NotificationChannel }).FirstOrDefaultAsync(ct);
        if (recipient is null) return HouseholdNotifyOutcome.NoRecipient;
        if (exceptUserId == recipient.UserId) return HouseholdNotifyOutcome.Skipped;

        var now = time.GetUtcNow();
        var quotaFull = false;
        if (recipient.Channel == NotificationChannel.Sms)
        {
            if (!await SmsQuotaFull(recipient.PersonId, now, ct))
            {
                db.SmsOutbox.Add(new SmsOutboxItem
                {
                    Id = Guid.CreateVersion7(), PersonId = recipient.PersonId, Type = type, Text = smsText.Length <= 300 ? smsText : smsText[..300], CreatedAt = now,
                    FallbackTitle = title.Length <= 100 ? title : title[..100], FallbackBody = body.Length <= 500 ? body : body[..500],
                });
                return HouseholdNotifyOutcome.Sms;
            }
            quotaFull = true;
        }
        db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), UserId = recipient.UserId, Type = type, Title = title, Body = body, CreatedAt = now });
        return quotaFull ? HouseholdNotifyOutcome.InAppSmsQuotaFull : HouseholdNotifyOutcome.InApp;
    }

    /// <summary>İş bildirimi SMS türleri (kendi günlük kotası vardır; güvenlik uyarılarından ayrı).</summary>
    public static bool IsNoticeType(string type) => type.StartsWith("advance.", StringComparison.Ordinal) || type.StartsWith("reservation.", StringComparison.Ordinal);

    /// <summary>Son 24 saatte GERÇEKTEN gönderilen + henüz sırada bekleyen (bu işlemde eklenenler dahil) iş bildirimi SMS'i sınırı doldurdu mu?</summary>
    private async Task<bool> SmsQuotaFull(Guid personId, DateTimeOffset now, CancellationToken ct)
    {
        var since = now.AddHours(-24);
        var sent = await db.SmsLog.CountAsync(s => s.PersonId == personId && s.Kind == SmsKind.Notice && s.SentAt > since, ct);
        var queued = await db.SmsOutbox.CountAsync(x => x.PersonId == personId && (x.Type.StartsWith("advance.") || x.Type.StartsWith("reservation.")) && x.ProcessedAt == null && x.FailedAt == null, ct);
        var unsaved = db.SmsOutbox.Local.Count(x => x.PersonId == personId && IsNoticeType(x.Type) && db.Entry(x).State == EntityState.Added);
        return sent + queued + unsaved >= options.Value.Otp.MaxNoticeSmsPerPersonPerDay;
    }
}
