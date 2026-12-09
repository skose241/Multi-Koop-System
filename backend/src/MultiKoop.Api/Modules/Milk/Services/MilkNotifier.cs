using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Milk.Domain;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.Api.Modules.Milk.Services;

/// <summary>
/// Süt uygulama içi bildirimleri: hanenin AKTİF sorumlusuna gider (SMS tercihli hanelere de uygulama içi; süt bildirimi SMS olarak gitmez).
/// İçerik kişisel veri taşımaz (miktar hanenin kendi bilgisidir). Komutun transaction'ında yazılır; SaveChanges çağıranındır.
/// </summary>
public interface IMilkNotifier
{
    /// <summary>
    /// Yeni kayıtlar. Birleştirme: aynı haneye aynı çağrıda birden çok kayıt varsa TEK bildirim ("N süt kaydı eklendi, toplam X kg");
    /// böylece offline eşitlemede bildirim seli olmaz (hane başına en çok 1 bildirim).
    /// </summary>
    Task NotifyRecorded(IReadOnlyList<MilkRecord> records, CancellationToken ct);

    Task NotifyCorrected(MilkRecord record, decimal oldKg, decimal newKg, CancellationToken ct);
}

internal sealed class MilkNotifier(AppDbContext db, TimeProvider time) : IMilkNotifier
{
    public async Task NotifyRecorded(IReadOnlyList<MilkRecord> records, CancellationToken ct)
    {
        if (records.Count == 0) return;
        var now = time.GetUtcNow();
        var today = TurkeyTime.ToLocalDate(now);
        var recipients = await ResponsibleUsers(records.Select(r => r.HouseholdId).Distinct().ToList(), ct);
        foreach (var group in records.GroupBy(r => r.HouseholdId))
        {
            if (!recipients.TryGetValue(group.Key, out var userId)) continue;
            var list = group.ToList();
            var (title, body) = list.Count == 1
                ? MilkNotificationText.Recorded(list[0].CollectionDate, today, list[0].Session, list[0].EffectiveKg)
                : MilkNotificationText.RecordedMany(list.Count, list.Sum(r => r.EffectiveKg), list.Min(r => r.CollectionDate), list.Max(r => r.CollectionDate));
            Add(userId, NotificationTypes.MilkRecorded, title, body, now);
        }
    }

    public async Task NotifyCorrected(MilkRecord record, decimal oldKg, decimal newKg, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var recipients = await ResponsibleUsers([record.HouseholdId], ct);
        if (!recipients.TryGetValue(record.HouseholdId, out var userId)) return;
        var (title, body) = MilkNotificationText.Corrected(record.CollectionDate, TurkeyTime.ToLocalDate(now), record.Session, oldKg, newKg);
        Add(userId, NotificationTypes.MilkCorrected, title, body, now);
    }

    private void Add(Guid userId, string type, string title, string body, DateTimeOffset now) =>
        db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), UserId = userId, Type = type, Title = title, Body = body, CreatedAt = now });

    private async Task<Dictionary<Guid, Guid>> ResponsibleUsers(IReadOnlyList<Guid> householdIds, CancellationToken ct) =>
        await db.HouseholdResponsibles.AsNoTracking()
            .Where(r => householdIds.Contains(r.HouseholdId) && r.ValidTo == null)
            .Join(db.Users.Where(u => u.Status != UserStatus.Inactive), r => r.PersonId, u => u.PersonId, (r, u) => new { r.HouseholdId, UserId = u.Id })
            .ToDictionaryAsync(x => x.HouseholdId, x => x.UserId, ct);
}
