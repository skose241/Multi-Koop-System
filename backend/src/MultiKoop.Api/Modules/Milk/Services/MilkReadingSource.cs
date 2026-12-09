using Microsoft.Extensions.Options;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Modules.Milk.Domain;

namespace MultiKoop.Api.Modules.Milk.Services;

/// <param name="Kg">Cihazın okuduğu değer (kg).</param>
/// <param name="MeasuredAt">Ölçüm anı (cihaz saati).</param>
/// <param name="ReadingId">Cihaz/okuma başvurusu; süt kaydına <c>DeviceReadingId</c> olarak yazılır (denetim izi).</param>
public sealed record MilkReading(decimal Kg, DateTimeOffset MeasuredAt, string ReadingId);

/// <summary>
/// Süt ölçüm cihazı arayüzü (dış bağımlılık). Gerçek cihaz bağlanana kadar sahte uygulama kullanılır
/// (Development/Testing); Production'da cihaz yoksa <c>device_unavailable</c> (503) döner ve elle giriş kullanılır.
/// Gerçek cihaz API'si bu arayüzü uygulayıp <c>MilkModule</c>'de kaydedilir; başka yer değişmez.
/// </summary>
public interface IMilkReadingSource
{
    /// <summary>Hane için cihazın son okuduğu değer. Cihaza ulaşılamazsa <c>device_unavailable</c>.</summary>
    Task<MilkReading> ReadLatest(Guid householdId, MilkSession session, CancellationToken ct);
}

/// <summary>Sahte cihaz: <c>Milk:MockDevice:FixedKg</c> doluysa hep o değer (deterministik; testler), değilse makul aralıkta rastgele (0,1 kg adımlı).</summary>
internal sealed class MockMilkReadingSource(IOptions<MilkOptions> options, TimeProvider time) : IMilkReadingSource
{
    public Task<MilkReading> ReadLatest(Guid householdId, MilkSession session, CancellationToken ct)
    {
        var o = options.Value.MockDevice;
        var kg = o.FixedKg ?? Math.Round((decimal)(Random.Shared.NextDouble()) * (o.MaxKg - o.MinKg) + o.MinKg, 1);
        var now = time.GetUtcNow();
        return Task.FromResult(new MilkReading(kg, now, $"mock-{now:yyyyMMddHHmmssfff}-{Random.Shared.Next(1000, 9999)}"));
    }
}

/// <summary>Gerçek cihaz bağlı değilken (Production): okuma yok; toplayıcı elle girer.</summary>
internal sealed class UnavailableMilkReadingSource : IMilkReadingSource
{
    public Task<MilkReading> ReadLatest(Guid householdId, MilkSession session, CancellationToken ct) =>
        throw new ApiException(ApiErrorCodes.DeviceUnavailable, "Ölçüm cihazı bağlı değil; miktarı elle girin.", StatusCodes.Status503ServiceUnavailable);
}
