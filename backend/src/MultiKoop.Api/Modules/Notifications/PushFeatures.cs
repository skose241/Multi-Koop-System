using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Auth.Services;

namespace MultiKoop.Api.Modules.Notifications;

/// <param name="PushToken">Expo push belirteci.</param>
/// <param name="DeviceToken">Girişte verilen cihaz belirteci (push bu cihazın oturumuna bağlanır).</param>
public sealed record RegisterPushDeviceRequest(string PushToken, string DeviceToken);

/// <param name="Registered">false: cihaz tanınmıyor (oturum kapanmış/iptal edilmiş); yeni girişten sonra tekrar denenir.</param>
public sealed record RegisterPushDeviceResult(bool Registered);

[AuthenticatedOnly]
public sealed record RegisterPushDeviceCommand(string PushToken, string DeviceToken) : ICommand<RegisterPushDeviceResult>;

public sealed class RegisterPushDeviceValidator : AbstractValidator<RegisterPushDeviceCommand>
{
    public RegisterPushDeviceValidator()
    {
        RuleFor(x => x.PushToken).Must(PushRules.IsValidToken).WithMessage("Bildirim belirteci geçersiz.");
        RuleFor(x => x.DeviceToken).NotEmpty().MaximumLength(100);
    }
}

internal sealed class RegisterPushDeviceHandler(AppDbContext db, ICurrentUser me, SessionService sessions, TimeProvider time)
    : ICommandHandler<RegisterPushDeviceCommand, RegisterPushDeviceResult>
{
    public async Task<RegisterPushDeviceResult> Handle(RegisterPushDeviceCommand c, CancellationToken ct)
    {
        var device = await sessions.FindRecognizedDevice(c.DeviceToken, me.UserId!.Value, ct);
        if (device is null) return new RegisterPushDeviceResult(false);

        var existing = await db.PushDevices.Where(p => p.Token == c.PushToken || p.TrustedDeviceId == device.Id).ToListAsync(ct);
        if (existing is [var only] && only.Token == c.PushToken && only.TrustedDeviceId == device.Id) return new RegisterPushDeviceResult(true);

        // Telefon el değiştirdiyse (aynı belirteç, başka kişi) ya da belirteç yenilendiyse eski bağ kalkar.
        db.PushDevices.RemoveRange(existing);
        await db.SaveChangesAsync(ct);
        db.PushDevices.Add(new PushDevice { Id = Guid.CreateVersion7(), TrustedDeviceId = device.Id, Token = c.PushToken, CreatedAt = time.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        return new RegisterPushDeviceResult(true);
    }
}

public interface IPushProcessor
{
    /// <summary>Bekleyen push'ları gönderir; işlenen kuyruk satırı sayısını döner.</summary>
    Task<int> ProcessPending(CancellationToken ct);
    /// <summary>Gönderilmişlerin sonucunu sorar; uygulamanın silindiği telefonların kaydını kaldırır.</summary>
    Task CheckReceipts(CancellationToken ct);
    /// <summary>Oturumu kapanmış (çıkış, PIN/sorumlu değişimi) telefonların push belirtecini siler (KVKK: gereksiz saklanmaz).</summary>
    Task RemoveRevokedDevices(CancellationToken ct);
}

/// <summary>
/// Push kuyruğu. İş alma <c>FOR UPDATE SKIP LOCKED</c>. Push en iyi çaba iledir: kalıcı kayıt uygulama içi bildirimdir; gönderilemeyen push
/// sınırlı sayıda denenip bırakılır. Yanıtı kaybolan istek yeniden gönderilebilir (nadiren çift bildirim; kayıp yerine tercih edilir).
/// </summary>
public sealed class PushProcessor(
    AppDbContext db, IPushSender sender, IOptions<PushOptions> options, IOptions<AuthOptions> auth, TimeProvider time, ILogger<PushProcessor> logger) : IPushProcessor
{
    private const int ClaimSize = 100;
    private static readonly TimeSpan ReceiptDelay = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ReceiptRetention = TimeSpan.FromHours(24); // Expo sonuçları bu sürede siler

    private sealed record Target(Guid NotificationId, string Type, string Token);

    public async Task<int> ProcessPending(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = time.GetUtcNow();
        var items = await QueueClaims.ClaimPushOutbox(db, now, ClaimSize, ct);
        if (items.Count == 0) return 0;

        var targets = await FindTargets(items.Select(i => i.NotificationId).ToList(), now, ct);
        var failed = new HashSet<Guid>();
        foreach (var chunk in targets.Chunk(IPushSender.MaxMessages))
        {
            var messages = chunk.Select(t => { var (title, body) = PushText.For(t.Type); return new PushMessage(t.Token, title, body, t.NotificationId, t.Type); }).ToList();
            IReadOnlyList<PushResult> results;
            try { results = await sender.Send(messages, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Push gönderilemedi ({Count} mesaj); yeniden denenecek.", messages.Count);
                failed.UnionWith(chunk.Select(t => t.NotificationId));
                continue;
            }
            await SaveResults(messages, results, now, ct);
        }

        foreach (var item in items)
        {
            if (failed.Contains(item.NotificationId) && ++item.Attempts < options.Value.MaxAttempts)
                item.NextAttemptAt = now.AddSeconds(options.Value.RetryBackoffSeconds * item.Attempts);
            else
                db.PushOutbox.Remove(item);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return items.Count;
    }

    /// <summary>Okunmamış ve güncel bildirimlerin, oturumu hâlâ geçerli telefonları.</summary>
    private async Task<List<Target>> FindTargets(List<Guid> notificationIds, DateTimeOffset now, CancellationToken ct)
    {
        var notBefore = now.AddHours(-options.Value.MaxAgeHours);
        var seenAfter = now.AddDays(-auth.Value.Refresh.DeviceRecognitionDays);
        return await (
            from n in db.Notifications
            join u in db.Users on n.UserId equals u.Id
            join d in db.TrustedDevices on u.Id equals d.UserId
            join p in db.PushDevices on d.Id equals p.TrustedDeviceId
            where notificationIds.Contains(n.Id) && n.ReadAt == null && n.CreatedAt > notBefore
                && u.Status == UserStatus.Active && d.RevokedAt == null && d.LastSeenAt > seenAfter
            orderby n.Id
            select new Target(n.Id, n.Type, p.Token)).AsNoTracking().ToListAsync(ct);
    }

    private async Task SaveResults(List<PushMessage> messages, IReadOnlyList<PushResult> results, DateTimeOffset now, CancellationToken ct)
    {
        var gone = new HashSet<string>();
        for (var i = 0; i < messages.Count; i++)
        {
            if (results[i].TicketId is { } ticket) db.PushTickets.Add(new PushTicket { Id = ticket, Token = messages[i].Token, CreatedAt = now });
            else if (results[i].Error == IPushSender.DeviceNotRegistered) gone.Add(messages[i].Token);
            else logger.LogError("Push reddedildi: {Error}.", results[i].Error);
        }
        await RemoveDevices(gone, ct);
    }

    public async Task CheckReceipts(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var due = now - ReceiptDelay;
        var tickets = await db.PushTickets.Where(t => t.CreatedAt <= due).OrderBy(t => t.CreatedAt).Take(IPushSender.MaxReceipts).ToListAsync(ct);
        if (tickets.Count == 0) return;
        var receipts = await sender.Receipts(tickets.Select(t => t.Id).ToList(), ct);

        var gone = new HashSet<string>();
        foreach (var t in tickets)
        {
            if (receipts.TryGetValue(t.Id, out var error))
            {
                if (error == IPushSender.DeviceNotRegistered) gone.Add(t.Token);
                // InvalidCredentials / MismatchSenderId: Expo hesabındaki Firebase anahtarı eksik ya da yanlış; hiçbir push ulaşmaz.
                else if (error is not null) logger.LogError("Push telefona ulaştırılamadı: {Error}.", error);
            }
            else if (t.CreatedAt > now - ReceiptRetention) continue; // sonucu henüz yok
            db.PushTickets.Remove(t);
        }
        await RemoveDevices(gone, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveRevokedDevices(CancellationToken ct)
    {
        var revoked = await db.PushDevices.Where(p => db.TrustedDevices.Any(d => d.Id == p.TrustedDeviceId && d.RevokedAt != null)).Take(500).ToListAsync(ct);
        if (revoked.Count == 0) return;
        db.PushDevices.RemoveRange(revoked);
        await db.SaveChangesAsync(ct);
    }

    private async Task RemoveDevices(HashSet<string> tokens, CancellationToken ct)
    {
        if (tokens.Count == 0) return;
        db.PushDevices.RemoveRange(await db.PushDevices.Where(p => tokens.Contains(p.Token)).ToListAsync(ct));
    }
}

/// <summary>Push kuyruğunu yoklar; dakikada bir gönderim sonuçlarını sorar ve kapanmış oturumların telefonlarını siler.</summary>
public sealed class PushBackgroundWorker(IServiceScopeFactory scopes, IOptions<PushOptions> options, ILogger<PushBackgroundWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled || StartupGuards.IsDocumentGeneration) return;
        var delay = TimeSpan.FromSeconds(Math.Max(1, options.Value.PollSeconds));
        var lastReceipts = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                while (await Run(p => p.ProcessPending(stoppingToken)) > 0) { }
                if (DateTimeOffset.UtcNow - lastReceipts > TimeSpan.FromMinutes(1))
                {
                    lastReceipts = DateTimeOffset.UtcNow;
                    await Run(async p => { await p.RemoveRevokedDevices(stoppingToken); return 0; });
                    await Run(async p => { await p.CheckReceipts(stoppingToken); return 0; });
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Push arka plan işi hatası.");
            }
            try { await Task.Delay(delay, stoppingToken); } catch (OperationCanceledException) { }
        }
    }

    private async Task<int> Run(Func<IPushProcessor, Task<int>> work)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<IPushProcessor>());
    }
}
