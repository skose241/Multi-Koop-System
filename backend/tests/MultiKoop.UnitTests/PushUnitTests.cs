using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.UnitTests;

public class PushUnitTests
{
    [Fact]
    public void Every_notification_type_has_its_own_push_text_without_numbers()
    {
        var types = typeof(NotificationTypes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.NotEmpty(types);
        foreach (var t in types)
        {
            var (title, body) = PushText.For(t);
            Assert.NotEqual(PushText.Fallback, (title, body));
            Assert.DoesNotContain(title + body, char.IsDigit);
            Assert.DoesNotContain("kg", body);
        }
        Assert.Equal(PushText.Fallback, PushText.For("yeni.tur"));
    }

    [Theory]
    [InlineData("ExponentPushToken[abc-DEF_123]", true)]
    [InlineData("ExpoPushToken[abc]", true)]
    [InlineData("ExponentPushToken[]", false)]
    [InlineData("ExponentPushToken[abc]\n", false)]
    [InlineData("abc", false)]
    [InlineData(null, false)]
    public void Token_format(string? token, bool valid) => Assert.Equal(valid, PushRules.IsValidToken(token));

    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request; public string Sent = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request; Sent = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static ExpoPushSender Sender(Handler h, string? accessToken = null) => new(new HttpClient(h), Options.Create(new PushOptions { ExpoAccessToken = accessToken }));
    private static PushMessage Message(string token) => new(token, "Başlık", "Metin", Guid.Empty, "milk.recorded");

    [Fact]
    public async Task Expo_send_maps_request_and_tickets_in_order()
    {
        var h = new Handler(HttpStatusCode.OK, """{"data":[{"status":"ok","id":"t1"},{"status":"error","message":"m","details":{"error":"DeviceNotRegistered"}},{"status":"error","message":"m"}]}""");
        var r = await Sender(h, "gizli").Send([Message("a"), Message("b"), Message("c")], default);
        Assert.Equal([new("t1", null), new(null, "DeviceNotRegistered"), new(null, "unknown")], r);
        Assert.Equal("https://exp.host/--/api/v2/push/send", h.Request!.RequestUri!.ToString());
        Assert.Equal("Bearer gizli", h.Request.Headers.Authorization!.ToString());
        var first = JsonDocument.Parse(h.Sent).RootElement[0];
        Assert.Equal(("a", "high", "default"), (first.GetProperty("to").GetString(), first.GetProperty("priority").GetString(), first.GetProperty("channelId").GetString()));
        Assert.Equal("milk.recorded", first.GetProperty("data").GetProperty("type").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "{}")]
    [InlineData(HttpStatusCode.OK, "{\"data\":[]}")]
    [InlineData(HttpStatusCode.OK, "{}")]
    public async Task Expo_send_throws_when_the_result_is_unknown(HttpStatusCode status, string body) =>
        await Assert.ThrowsAsync<HttpRequestException>(() => Sender(new Handler(status, body)).Send([Message("a")], default));

    [Fact]
    public async Task Expo_receipts_omit_unknown_ids()
    {
        var h = new Handler(HttpStatusCode.OK, """{"data":{"t1":{"status":"ok"},"t2":{"status":"error","details":{"error":"InvalidCredentials"}}}}""");
        var r = await Sender(h).Receipts(["t1", "t2", "t3"], default);
        Assert.Equal(2, r.Count);
        Assert.Null(r["t1"]);
        Assert.Equal("InvalidCredentials", r["t2"]);
        Assert.Null(h.Request!.Headers.Authorization);
    }
}
