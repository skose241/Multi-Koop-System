using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Access.Features;
using MultiKoop.Api.Modules.Notifications;
using MultiKoop.Api.Modules.Reservations.Domain;

namespace MultiKoop.Api.Modules.Reservations.Services;

public interface IReservationExpiryProcessor
{
    /// <summary>Başlama saatine kadar onaylanmamış bekleyen talepleri düşürür (Expired) ve haneye bildirir; işlenen sayısını döner.</summary>
    Task<int> ProcessDue(CancellationToken ct);
}

/// <summary>
/// Süre dolumu işçisi (arka plan; Avans süre işçisiyle aynı kalıp): başlama saati gelmiş bekleyen talebi Expired yapar, haneye bildirim yazar (kanal tercihine göre uygulama içi / SMS)
/// ve kullanıcısız "sistem" işlemi olarak audit'e düşer. Her talep KENDİ transaction'ında ve rezervasyon kilidi altında işlenir (onay/red/iptal ile yarışta yalnızca biri kazanır).
/// İşçi gecikse bile okuma ve onay tarafı süresi geçmiş talebi zaten geçerli saymaz; talep açılırken de ilgili kaynaktaki süresi geçmiş talepler düşürülür.
/// </summary>
internal sealed class ReservationExpiryProcessor(IServiceScopeFactory scopes, TimeProvider time, ILogger<ReservationExpiryProcessor> logger) : IReservationExpiryProcessor
{
    private const int BatchSize = 200;

    public async Task<int> ProcessDue(CancellationToken ct)
    {
        var done = 0;
        var failed = new HashSet<Guid>();
        for (var i = 0; i < BatchSize; i++)
        {
            Guid? id = null;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var now = time.GetUtcNow();
                var skip = failed.ToList();
                var candidates = await db.Reservations.AsNoTracking().Where(r => r.Status == ReservationStatus.Pending && r.StartAt <= now && !skip.Contains(r.Id))
                    .OrderBy(r => r.StartAt).ThenBy(r => r.Id).Select(r => r.Id).Take(1).ToListAsync(ct);
                if (candidates.Count == 0) break;
                id = candidates[0];

                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await AdvisoryLocks.Acquire(db, AdvisoryLocks.Reservation(id.Value), ct);
                var r = await db.Reservations.FirstAsync(x => x.Id == id, ct); // kilitten SONRA taze okuma (onay/red araya girmiş olabilir)
                now = time.GetUtcNow();
                if (!ReservationRules.IsStalePending(r.Status, r.StartAt, now))
                {
                    await tx.CommitAsync(ct);
                    failed.Add(id.Value);
                    continue;
                }

                r.Status = ReservationStatus.Expired;
                r.ExpiredAt = now;
                var resourceName = await db.ReservationResources.AsNoTracking().Where(x => x.Id == r.ResourceId).Select(x => x.Name).FirstAsync(ct);
                var (title, body, sms) = ReservationNotificationText.Expired(resourceName, r.StartAt, r.EndAt);
                await scope.ServiceProvider.GetRequiredService<IHouseholdNotifier>().Notify(r.HouseholdId, NotificationTypes.ReservationExpired, title, body, sms, null, ct);
                db.AuditLogs.Add(new AuditLog
                {
                    Id = Guid.CreateVersion7(), OccurredAt = now, Operation = SystemAuditOperations.ReservationExpiry, Success = true,
                    OnBehalfOfHouseholdId = r.HouseholdId, Note = "sistem: bekleyen rezervasyon talebi başlama saatine kadar onaylanmadı",
                    Details = JsonSerializer.Serialize(new AuditDetails { Summary = "Onaylanmayan rezervasyon talebi başlama saati geldiği için düştü (Expired)." }, AuditRecorder.Json),
                    Changes = "[]",
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                done++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Rezervasyon süre dolumu işlenemedi; sonraki turda yeniden denenecek."); // içerik loglanmaz
                if (id is not { } failedId) break;
                failed.Add(failedId);
            }
        }
        return done;
    }
}

public sealed class ReservationExpiryWorker(IServiceScopeFactory scopes, IOptions<ReservationOptions> options, ILogger<ReservationExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Expiry.Enabled || StartupGuards.IsDocumentGeneration) return;
        var delay = TimeSpan.FromSeconds(Math.Max(5, options.Value.Expiry.PollSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IReservationExpiryProcessor>().ProcessDue(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Rezervasyon süre dolumu işçisi hatası.");
            }
            try { await Task.Delay(delay, stoppingToken); } catch (OperationCanceledException) { }
        }
    }
}
