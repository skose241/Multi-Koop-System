using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Settlement;

namespace MultiKoop.Api.Modules.Ledger.Services;

/// <summary>Defterden hakediş hesabına girdi üretir: veritabanında hane + kategori + yön bazında toplanır (satır sayısından bağımsız hızlı).</summary>
internal static class LedgerAggregates
{
    public static async Task<List<CalcEntry>> ForPeriod(AppDbContext db, Guid periodId, Guid? householdId, CancellationToken ct)
    {
        var query = db.LedgerEntries.AsNoTracking().Where(e => e.PeriodId == periodId);
        if (householdId is { } hid) query = query.Where(e => e.HouseholdId == hid);
        var rows = await query.GroupBy(e => new { e.HouseholdId, e.Category, e.Direction })
            .Select(g => new { g.Key.HouseholdId, g.Key.Category, g.Key.Direction, Total = g.Sum(e => e.Amount) })
            .ToListAsync(ct);
        return rows.Select(r => new CalcEntry(r.HouseholdId, r.Category, r.Direction, r.Total)).ToList();
    }

    public static string CategoryLabel(LedgerCategory c) => c switch
    {
        LedgerCategory.MilkEarning => "Süt alacağı",
        LedgerCategory.ModuleCharge => "Modül kesintisi",
        LedgerCategory.Payout => "Çiftçiye ödeme",
        LedgerCategory.OpeningBalance => "Açılış bakiyesi",
        LedgerCategory.CarryOver => "Önceki dönemden devir",
        _ => c.ToString(),
    };
}
