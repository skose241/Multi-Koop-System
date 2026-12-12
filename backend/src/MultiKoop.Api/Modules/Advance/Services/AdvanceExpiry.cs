using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Access.Features;
using MultiKoop.Api.Modules.Advance.Domain;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.Api.Modules.Advance.Services;

public interface IAdvanceExpiryProcessor
{
    /// <summary>Süresi dolmuş onaylı avansları iptal eder (Expired) ve çiftçiye bildirir; işlenen sayısını döner.</summary>
    Task<int> ProcessDue(CancellationToken ct);
}

/// <summary>
/// Süre dolumu işçisi (arka plan; Hangfire yok): onaylanıp son ödeme anına kadar ödenmeyen avansı Expired yapar, çiftçiye bildirim yazar
/// (kanal tercihine göre uygulama içi / SMS; push bildirimle birlikte kuyruğa girer) ve kullanıcısız "sistem" işlemi olarak audit'e düşer.
/// Her avans KENDİ transaction'ında ve avans kilidi altında işlenir; ödeme ile aynı kilidi kullandığından ödeme/süre dolumu yarışında yalnızca biri kazanır
/// (kilitten sonra durum taze okunur). Tekrar çalıştırmak güvenlidir (zaten Expired/Paid olan atlanır). Bir avansın hatası diğerlerini engellemez.
/// </summary>
internal sealed class AdvanceExpiryProcessor(IServiceScopeFactory scopes, TimeProvider time, ILogger<AdvanceExpiryProcessor> logger) : IAdvanceExpiryProcessor
{
    private const int BatchSize = 100;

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
                var candidates = await db.AdvanceRequests.AsNoTracking()
                    .Where(r => r.Status == AdvanceStatus.Approved && r.ExpiresAt <= now && !skip.Contains(r.Id))
                    .OrderBy(r => r.ExpiresAt).ThenBy(r => r.Id).Select(r => r.Id).Take(1).ToListAsync(ct);
                if (candidates.Count == 0) break;
                id = candidates[0];

                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await AdvisoryLocks.Acquire(db, AdvisoryLocks.Advance(id.Value), ct);
                var request = await db.AdvanceRequests.FirstAsync(r => r.Id == id, ct); // kilitten SONRA taze okuma (ödeme araya girmiş olabilir)
                now = time.GetUtcNow();
                if (request.Status != AdvanceStatus.Approved || request.ExpiresAt is not { } expiresAt || !AdvanceRules.IsExpired(expiresAt, now))
                {
                    await tx.CommitAsync(ct);
                    failed.Add(id.Value); // bu turda tekrar seçilmesin (ödenmiş ya da süresi uzamış)
                    continue;
                }

                request.Status = AdvanceStatus.Expired;
                request.ExpiredAt = now;
                var notifier = scope.ServiceProvider.GetRequiredService<IHouseholdNotifier>();
                var (title, body, sms) = AdvanceNotificationText.Expired(request.Amount);
                await notifier.Notify(request.HouseholdId, NotificationTypes.AdvanceExpired, title, body, sms, null, ct);
                db.AuditLogs.Add(new AuditLog
                {
                    Id = Guid.CreateVersion7(), OccurredAt = now, Operation = SystemAuditOperations.AdvanceExpiry, Success = true,
                    OnBehalfOfHouseholdId = request.HouseholdId, Note = "sistem: onaylı avansın süresi doldu, otomatik iptal",
                    Details = JsonSerializer.Serialize(new AuditDetails { Summary = "Onaylanan avans süresi içinde ödenmediği için iptal edildi (Expired)." }, AuditRecorder.Json),
                    Changes = "[]",
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                done++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Avans süre dolumu işlenemedi; sonraki turda yeniden denenecek."); // içerik loglanmaz
                if (id is not { } failedId) break;
                failed.Add(failedId);
            }
        }
        return done;
    }
}

public sealed class AdvanceExpiryWorker(IServiceScopeFactory scopes, IOptions<AdvanceOptions> options, ILogger<AdvanceExpiryWorker> logger) : BackgroundService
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
                await scope.ServiceProvider.GetRequiredService<IAdvanceExpiryProcessor>().ProcessDue(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Avans süre dolumu işçisi hatası."); // açılışta veritabanı hazır değilse sonraki turda tekrar denenir
            }
            try { await Task.Delay(delay, stoppingToken); } catch (OperationCanceledException) { }
        }
    }
}
