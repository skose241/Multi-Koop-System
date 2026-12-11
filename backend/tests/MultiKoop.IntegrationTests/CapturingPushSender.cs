using Microsoft.Extensions.DependencyInjection;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.IntegrationTests;

/// <summary>Expo yerine geçer: gönderilenleri tutar, istenen hataları üretir.</summary>
public sealed class CapturingPushSender : IPushSender
{
    private int _ticket;
    public List<PushMessage> Messages { get; } = [];
    public List<int> BatchSizes { get; } = [];
    /// <summary>Verilirse istek tümüyle başarısız olur (ağ/5xx).</summary>
    public Func<IReadOnlyList<PushMessage>, bool> Fail { get; set; } = _ => false;
    public Dictionary<string, string> TicketErrors { get; } = [];
    /// <summary>Takip numarası -> hata (null: ulaştı). Burada olmayanın sonucu belirsizdir.</summary>
    public Dictionary<string, string?> ReceiptResults { get; } = [];

    public Task<IReadOnlyList<PushResult>> Send(IReadOnlyList<PushMessage> messages, CancellationToken ct)
    {
        if (Fail(messages)) throw new HttpRequestException("test: Expo'ya ulaşılamadı");
        BatchSizes.Add(messages.Count);
        Messages.AddRange(messages);
        return Task.FromResult<IReadOnlyList<PushResult>>(messages.Select(m => TicketErrors.TryGetValue(m.Token, out var e)
            ? new PushResult(null, e) : new PushResult($"{Guid.NewGuid()}-{++_ticket}", null)).ToList());
    }

    public Task<IReadOnlyDictionary<string, string?>> Receipts(IReadOnlyList<string> ticketIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, string?>>(ReceiptResults.Where(r => ticketIds.Contains(r.Key)).ToDictionary());
}
