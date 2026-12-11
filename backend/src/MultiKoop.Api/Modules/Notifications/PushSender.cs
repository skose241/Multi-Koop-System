using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace MultiKoop.Api.Modules.Notifications;

public sealed class PushOptions
{
    public const string Section = "Push";
    public bool Enabled { get; set; } = true;
    public int PollSeconds { get; set; } = 2;
    public int MaxAttempts { get; set; } = 5;
    public int RetryBackoffSeconds { get; set; } = 30;
    /// <summary>Bu kadar saatten eski bildirim için push gönderilmez (sunucu uzun süre kapalı kaldıysa); uygulama içinde yine görünür.</summary>
    public int MaxAgeHours { get; set; } = 24;
    /// <summary>İsteğe bağlı Expo erişim belirteci (Expo panelinde "push security" açılırsa zorunlu). Depoya yazılmaz.</summary>
    public string? ExpoAccessToken { get; set; }
}

public sealed record PushMessage(string Token, string Title, string Body, Guid NotificationId, string Type);

/// <param name="TicketId">Kabul edildiyse takip numarası.</param>
/// <param name="Error">Reddedildiyse Expo hata kodu (ör. <c>DeviceNotRegistered</c>).</param>
public sealed record PushResult(string? TicketId, string? Error);

/// <summary>Push sağlayıcısı. İsteğin tamamı başarısızsa (ağ, 429, 5xx) istisna fırlatır; mesaj başına sonuç aynı sırayla döner.</summary>
public interface IPushSender
{
    const int MaxMessages = 100;
    const int MaxReceipts = 1000;
    const string DeviceNotRegistered = "DeviceNotRegistered";

    Task<IReadOnlyList<PushResult>> Send(IReadOnlyList<PushMessage> messages, CancellationToken ct);
    /// <summary>Takip numarası -> hata kodu (başarılıysa null). Sonucu henüz belli olmayanlar sözlükte YOKTUR.</summary>
    Task<IReadOnlyDictionary<string, string?>> Receipts(IReadOnlyList<string> ticketIds, CancellationToken ct);
}

/// <summary>Expo Push API (https://docs.expo.dev/push-notifications/sending-notifications/). Belirteç ve içerik loglanmaz.</summary>
public sealed class ExpoPushSender(HttpClient http, IOptions<PushOptions> options) : IPushSender
{
    private const string BaseUrl = "https://exp.host/--/api/v2/push/";
    private const string UnknownError = "unknown";

    public async Task<IReadOnlyList<PushResult>> Send(IReadOnlyList<PushMessage> messages, CancellationToken ct)
    {
        var body = messages.Select(m => new ExpoMessage(m.Token, m.Title, m.Body, "default", "high", 24 * 3600, new ExpoData(m.NotificationId, m.Type))).ToList();
        var data = (await Post<ExpoSendResponse>("send", body, ct)).Data;
        if (data is null || data.Count != messages.Count) throw new HttpRequestException("Expo push yanıtı beklenen biçimde değil.");
        return data.Select(t => t.Status == "ok" ? new PushResult(t.Id, null) : new PushResult(null, t.Details?.Error ?? UnknownError)).ToList();
    }

    public async Task<IReadOnlyDictionary<string, string?>> Receipts(IReadOnlyList<string> ticketIds, CancellationToken ct)
    {
        var data = (await Post<ExpoReceiptsResponse>("getReceipts", new { ids = ticketIds }, ct)).Data
            ?? throw new HttpRequestException("Expo push yanıtı beklenen biçimde değil.");
        return data.ToDictionary(x => x.Key, x => x.Value.Status == "ok" ? null : x.Value.Details?.Error ?? UnknownError);
    }

    private async Task<T> Post<T>(string path, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + path) { Content = JsonContent.Create(body, body.GetType()) };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(options.Value.ExpoAccessToken))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ExpoAccessToken);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new HttpRequestException("Expo push yanıtı boş.");
    }

    // Android: "default" kanalı uygulama açılışında oluşturulur; öncelik verilmezse uyuyan telefonda gecikir.
    private sealed record ExpoMessage(
        [property: JsonPropertyName("to")] string To, [property: JsonPropertyName("title")] string Title, [property: JsonPropertyName("body")] string Body,
        [property: JsonPropertyName("channelId")] string ChannelId, [property: JsonPropertyName("priority")] string Priority,
        [property: JsonPropertyName("ttl")] int Ttl, [property: JsonPropertyName("data")] ExpoData Data);
    private sealed record ExpoData([property: JsonPropertyName("notificationId")] Guid NotificationId, [property: JsonPropertyName("type")] string Type);
    private sealed record ExpoSendResponse([property: JsonPropertyName("data")] List<ExpoStatus>? Data);
    private sealed record ExpoReceiptsResponse([property: JsonPropertyName("data")] Dictionary<string, ExpoStatus>? Data);
    private sealed record ExpoStatus(
        [property: JsonPropertyName("status")] string? Status, [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("details")] ExpoDetails? Details);
    private sealed record ExpoDetails([property: JsonPropertyName("error")] string? Error);
}
