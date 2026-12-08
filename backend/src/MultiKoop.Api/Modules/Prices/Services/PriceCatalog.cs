using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Persistence;

namespace MultiKoop.Api.Modules.Prices.Services;

/// <summary>Diğer modüllerin (süt, yem, su/makine...) fiyat sorgusu: işlem anındaki birim fiyat bundan okunup deftere snapshot olarak yazılır.</summary>
public interface IPriceCatalog
{
    /// <summary>Kalemin verilen andaki fiyatı; kalem yoksa ya da o ana kadar fiyat girilmemişse null.</summary>
    Task<decimal?> GetPriceAt(string itemCode, DateTimeOffset at, CancellationToken ct);
}

internal sealed class PriceCatalog(AppDbContext db) : IPriceCatalog
{
    public async Task<decimal?> GetPriceAt(string itemCode, DateTimeOffset at, CancellationToken ct) =>
        await db.PriceVersions.AsNoTracking()
            .Where(v => v.VoidedAt == null && v.ValidFrom <= at && db.PriceItems.Any(i => i.Id == v.PriceItemId && i.Code == itemCode))
            .OrderByDescending(v => v.ValidFrom).Select(v => (decimal?)v.Price).FirstOrDefaultAsync(ct);
}
