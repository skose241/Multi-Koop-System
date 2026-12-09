using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Notifications;
using MultiKoop.Api.Modules.Veterinary.Domain;

namespace MultiKoop.Api.Modules.Veterinary.Services;

public sealed class VetOptions
{
    public const string Section = "Vet";

    public ReminderOptions Reminders { get; set; } = new();

    public sealed class ReminderOptions
    {
        /// <summary>Arka plan işçisi açık mı (testler kapatıp işleyiciyi doğrudan çağırır).</summary>
        public bool Enabled { get; set; } = true;
        public int PollSeconds { get; set; } = 60;
        /// <summary>Hatırlatmanın gideceği Türkiye saati (kontrolden bir gün önce).</summary>
        public int HourLocal { get; set; } = VetReminderSchedule.DefaultHour;
    }
}

// ---- TÜRKVET (yayın öncesine bırakıldı: arayüz + bağlı olmayan uygulama) ----

/// <summary>TÜRKVET'ten dönen hayvan bilgisi (ileride eşitleme için).</summary>
public sealed record TurkvetAnimalInfo(string EarTag, AnimalSpecies? Species, string? Breed, AnimalSex? Sex, DateOnly? BirthDate);

/// <summary>
/// TÜRKVET entegrasyonu arayüzü. Şimdilik bağlı değildir (<see cref="NoOpTurkvetClient"/>): test sürecinde yokmuş gibi çalışılır.
/// Gerçek uygulama bu arayüzü gerçekleyip <c>VeterinaryModule</c>'de kaydedilir; hayvan kaydındaki <c>TurkvetStatus/TurkvetSyncedAt/TurkvetRef</c> alanları bunun içindir.
/// </summary>
public interface ITurkvetClient
{
    bool IsConnected { get; }
    /// <summary>Küpe numarasıyla hayvan bilgisi; bağlı değilse ya da bulunamazsa null.</summary>
    Task<TurkvetAnimalInfo?> LookupAnimal(string normalizedEarTag, CancellationToken ct);
}

internal sealed class NoOpTurkvetClient : ITurkvetClient
{
    public bool IsConnected => false;
    public Task<TurkvetAnimalInfo?> LookupAnimal(string normalizedEarTag, CancellationToken ct) => Task.FromResult<TurkvetAnimalInfo?>(null);
}

// ---- Erişim yardımcıları ----

/// <summary>İşlemin müşterisi: hane YA DA üye dışı müşteri (tam biri).</summary>
public readonly record struct VetParty(Guid? HouseholdId, Guid? CustomerId)
{
    public string Key => HouseholdId is { } h ? $"h:{h}" : $"c:{CustomerId}";
}

internal static class VetAccess
{
    public static ApiException NotFound(string what) => new(ApiErrorCodes.NotFound, $"{what} bulunamadı.", StatusCodes.Status404NotFound);

    /// <summary>
    /// Müşteriyi çözer: tam biri verilmeli; hane var olmalı; üye dışı müşteri çağıran veterinere ait olmalı (başkasınınki 404: varlığı sızmaz).
    /// </summary>
    public static async Task<VetParty> ResolveParty(AppDbContext db, Guid me, Guid? householdId, Guid? customerId, bool requireActiveCustomer, CancellationToken ct)
    {
        if ((householdId is null) == (customerId is null))
            throw new ApiException(ApiErrorCodes.BadRequest, "Müşteri olarak hane ya da üye dışı müşteriden tam biri seçilmelidir.");
        if (householdId is { } h)
        {
            if (!await db.Households.AsNoTracking().AnyAsync(x => x.Id == h, ct)) throw NotFound("Hane");
            return new VetParty(h, null);
        }
        var customer = await db.VetCustomers.AsNoTracking().Where(c => c.Id == customerId!.Value && c.VetUserId == me).Select(c => new { c.Id, c.IsActive }).FirstOrDefaultAsync(ct)
            ?? throw NotFound("Müşteri");
        if (requireActiveCustomer && !customer.IsActive)
            throw new ApiException(ApiErrorCodes.Conflict, "Bu müşteri pasif; yeni işlem için önce aktifleştirin.", StatusCodes.Status409Conflict);
        return new VetParty(null, customer.Id);
    }

    /// <summary>Müşteri bazında serileşme (ödeme, düzeltme, iptal). Açık transaction gerekir; başka kilitle birlikte alınmaz.</summary>
    public static Task LockParty(AppDbContext db, Guid me, VetParty party, CancellationToken ct) =>
        AdvisoryLocks.Acquire(db, AdvisoryLocks.VetParty(me, party.Key), ct);

    public static string MaskPhone(string phone) => PhoneNumber.Mask(phone);

    /// <summary>İşlemin iptal edilmemiş dağıtımlarının toplamı (ödenen tutar).</summary>
    public static IQueryable<VetPaymentAllocation> ActiveAllocations(AppDbContext db) =>
        db.VetPaymentAllocations.Where(a => a.Payment.CancelledAt == null);

    public static async Task<Dictionary<Guid, decimal>> PaidByRecord(AppDbContext db, IReadOnlyCollection<Guid> recordIds, CancellationToken ct) =>
        recordIds.Count == 0 ? new Dictionary<Guid, decimal>() :
        (await ActiveAllocations(db).AsNoTracking().Where(a => recordIds.Contains(a.RecordId))
            .GroupBy(a => a.RecordId).Select(g => new { Id = g.Key, Paid = g.Sum(x => x.Amount) }).ToListAsync(ct)).ToDictionary(x => x.Id, x => x.Paid);
}

// ---- Hatırlatma ----

/// <summary>Sonraki kontrol tarihi değişince/işlem iptal edilince hatırlatma satırını (aynı transaction'da) günceller. SaveChanges çağıranındır.</summary>
public interface IVetReminderPlanner
{
    Task Sync(VetRecord record, CancellationToken ct);
}

internal sealed class VetReminderPlanner(AppDbContext db, TimeProvider time, IOptions<VetOptions> options) : IVetReminderPlanner
{
    public async Task Sync(VetRecord record, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var existing = await db.VetReminders.FirstOrDefaultAsync(r => r.RecordId == record.Id, ct);
        var wanted = record is { Status: VetRecordStatus.Active, HouseholdId: not null, NextCheckDate: not null }
                     && VetReminderSchedule.ShouldSchedule(record.NextCheckDate.Value, now);

        if (!wanted)
        {
            // Üye dışı müşteriye bildirim yok; iptal/tarih kalktı/geçmiş tarih: bekleyen hatırlatma iptal edilir (gönderilmiş olan kalır).
            if (existing is { SentAt: null, CancelledAt: null }) { existing.CancelledAt = now; existing.UpdatedAt = now; }
            return;
        }

        var date = record.NextCheckDate!.Value;
        var kind = record.NextCheckKind ?? VetCheckKind.Checkup;
        var sendAt = VetReminderSchedule.SendAt(date, options.Value.Reminders.HourLocal);
        if (existing is null)
        {
            db.VetReminders.Add(new VetReminder
            {
                Id = Guid.CreateVersion7(), RecordId = record.Id, HouseholdId = record.HouseholdId!.Value, CheckDate = date, CheckKind = kind, SendAt = sendAt, UpdatedAt = now,
            });
            return;
        }
        if (existing.CheckDate == date && existing.SentAt is not null) return; // aynı tarih için zaten gönderildi: tekrar yok
        if (existing.CheckDate == date && existing.CheckKind == kind && existing.CancelledAt is null) return; // değişiklik yok
        existing.CheckDate = date;
        existing.CheckKind = kind;
        existing.SendAt = sendAt;
        existing.SentAt = null; // tarih değişti: yeni tarih için yeniden gönderilir
        existing.Attempts = 0;
        existing.NextAttemptAt = null;
        existing.CancelledAt = null;
        existing.UpdatedAt = now;
    }
}

public interface IVetReminderProcessor
{
    /// <summary>Zamanı gelen hatırlatmaları gönderir; gönderilen sayısını döner.</summary>
    Task<int> ProcessDue(CancellationToken ct);
}

/// <summary>
/// Hatırlatma işleyicisi (arka plan; Hangfire yok): zamanı gelen satırları hanenin AKTİF sorumlusuna uygulama içi bildirim olarak yazar.
/// Çoklu örnekte global advisory kilit altında tek örnek çalışır; her hatırlatma kendi transaction'ında işlenir ve bildirim ile
/// <c>SentAt</c> aynı transaction'da yazılır, bu yüzden tekrar gönderim olmaz. İçerik genel metindir (küpe no, ad, tutar yok).
/// </summary>
internal sealed class VetReminderProcessor(IServiceScopeFactory scopes, TimeProvider time, ILogger<VetReminderProcessor> logger) : IVetReminderProcessor
{
    private const int BatchSize = 50;

    public async Task<int> ProcessDue(CancellationToken ct)
    {
        var sent = 0;
        for (var i = 0; i < BatchSize; i++)
        {
            var (more, wasSent) = await ProcessNext(ct);
            if (wasSent) sent++;
            if (!more) break;
        }
        return sent;
    }

    private async Task<(bool More, bool Sent)> ProcessNext(CancellationToken ct)
    {
        Guid? claimed = null;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await AdvisoryLocks.Acquire(db, AdvisoryLocks.VetReminderRun, ct);
            var now = time.GetUtcNow();
            var reminder = await db.VetReminders.AsNoTracking()
                .Where(r => r.SentAt == null && r.CancelledAt == null && r.SendAt <= now && (r.NextAttemptAt == null || r.NextAttemptAt <= now))
                .OrderBy(r => r.SendAt).ThenBy(r => r.Id).FirstOrDefaultAsync(ct);
            if (reminder is null) return (false, false);
            claimed = reminder.Id;

            // Aynı müşteri için işlem düzeltme/iptal ile yarışmamak için müşteri kilidi alınır, sonra satır TAZE okunur
            // (kilit beklerken tarih/tür değişmiş ya da iptal edilmiş olabilir).
            var head = await db.VetRecords.AsNoTracking().Where(r => r.Id == reminder.RecordId).Select(r => new { r.VetUserId, r.HouseholdId, r.CustomerId }).FirstOrDefaultAsync(ct);
            if (head is not null) await VetAccess.LockParty(db, head.VetUserId, new VetParty(head.HouseholdId, head.CustomerId), ct);
            reminder = await db.VetReminders.FirstOrDefaultAsync(r => r.Id == reminder.Id, ct);
            if (reminder is null || reminder.SentAt is not null || reminder.CancelledAt is not null || reminder.SendAt > now || reminder.NextAttemptAt > now)
            { await tx.CommitAsync(ct); return (true, false); } // kilit beklerken değişti (tarih ertelendi/gönderildi/iptal): bu turda işlem yok
            var record = await db.VetRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Id == reminder.RecordId, ct);
            var decision = VetReminderSchedule.Decide(reminder.CheckDate, reminder.SendAt, reminder.SentAt, reminder.CancelledAt, now);
            var stale = record is not { Status: VetRecordStatus.Active } || record.NextCheckDate != reminder.CheckDate;
            var sentNow = false;
            if (stale || decision == VetReminderSchedule.Decision.Expired)
            {
                reminder.CancelledAt = now;
            }
            else
            {
                var recipient = await db.HouseholdResponsibles.AsNoTracking()
                    .Where(r => r.HouseholdId == reminder.HouseholdId && r.ValidTo == null)
                    .Join(db.Users.Where(u => u.Status != UserStatus.Inactive), r => r.PersonId, u => u.PersonId, (r, u) => (Guid?)u.Id).FirstOrDefaultAsync(ct);
                if (recipient is null) reminder.CancelledAt = now; // sorumlu/hesap yok: gönderilecek kimse yok
                else
                {
                    reminder.SentAt = now; reminder.Attempts = 0; reminder.NextAttemptAt = null;
                    db.Notifications.Add(new Notification
                    {
                        Id = Guid.CreateVersion7(), UserId = recipient.Value, Type = NotificationTypes.VetReminder, Title = VetReminderSchedule.Title,
                        Body = VetReminderSchedule.Body(reminder.CheckKind, reminder.CheckDate, TurkeyTime.ToLocalDate(now)), CreatedAt = now,
                    });
                    sentNow = true;
                }
            }
            reminder.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return (true, sentNow);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Veteriner hatırlatması işlenemedi; yeniden denenecek."); // içerik loglanmaz
            if (claimed is not { } id) return (false, false);
            var recorded = await RecordFailure(id, ct);
            return (recorded, false); // hata kaydedilemediyse (veritabanı yok) bu turu bırak
        }
    }

    /// <summary>
    /// Geçici hata: hatırlatma İPTAL EDİLMEZ; deneme sayacı artar ve geri çekilmeyle sonraki turlarda yeniden denenir.
    /// Eşik (<see cref="VetReminderSchedule.MaxAttempts"/>) aşılırsa iptal edilir ve hata düzeyinde loglanır.
    /// </summary>
    private async Task<bool> RecordFailure(Guid id, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var r = await db.VetReminders.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (r is null || r.SentAt is not null || r.CancelledAt is not null) return true;
            var now = time.GetUtcNow();
            r.Attempts++;
            r.UpdatedAt = now;
            if (r.Attempts >= VetReminderSchedule.MaxAttempts)
            {
                r.CancelledAt = now;
                logger.LogError("Veteriner hatırlatması {ReminderId} {Attempts} başarısız denemeden sonra iptal edildi.", id, r.Attempts);
            }
            else r.NextAttemptAt = now + VetReminderSchedule.Backoff(r.Attempts);
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Veteriner hatırlatmasının hata kaydı yazılamadı.");
            return false;
        }
    }
}

public sealed class VetReminderWorker(IServiceScopeFactory scopes, IOptions<VetOptions> options, ILogger<VetReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Reminders.Enabled || StartupGuards.IsDocumentGeneration) return;
        var delay = TimeSpan.FromSeconds(Math.Max(5, options.Value.Reminders.PollSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IVetReminderProcessor>().ProcessDue(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Veteriner hatırlatma işçisi hatası."); // açılışta veritabanı hazır değilse sonraki turda tekrar denenir
            }
            try { await Task.Delay(delay, stoppingToken); } catch (OperationCanceledException) { }
        }
    }
}
