using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.Api.Modules.Settlement;

/// <summary>Hesaba giren defter satırı özeti (saf hesap için; veritabanı varlığı değildir). Aynı hane+kategori+yön satırları toplanmış olabilir.</summary>
public readonly record struct CalcEntry(Guid HouseholdId, LedgerCategory Category, LedgerDirection Direction, decimal Amount);

/// <summary>
/// Bir hanenin bir dönemdeki hakediş kalemleri. Pozitif değerler: <see cref="MilkEarnings"/> alacak, <see cref="Deductions"/> kesinti,
/// <see cref="Payouts"/> ödenen, <see cref="CarryIn"/> devir (+ alacak / - borç). <see cref="ClosingBalance"/> pozitifse kooperatif haneye borçludur
/// (ödenmemiş alacak), negatifse hane kooperatife borçludur; ikisi de bir sonraki döneme devredilir.
/// </summary>
public sealed record HouseholdSettlement(
    Guid HouseholdId, decimal CarryIn, decimal MilkEarnings, decimal Deductions, decimal Payouts, decimal ClosingBalance);

/// <summary>Kapanışta sonraki döneme yazılacak devir kaydı.</summary>
public sealed record CarryOverPlan(Guid HouseholdId, LedgerDirection Direction, decimal Amount);

/// <summary>
/// Hakediş hesabı: DB'den, saatten ve kullanıcıdan bağımsız SAF sınıf (birim testle korunur).
/// Kapanış = süt alacağı - modül kesintileri + önceki dönemden devir - dönem içi ödemeler.
/// Yasal kesintiler (stopaj vb.) YOKTUR. Ters kayıtlar orijinal kategorisinde ters yönle gelir; kova net toplamı düzeltmeyi yansıtır.
/// Açılış bakiyesi devir gibi sayılır. Toplamlar kuruşlu satırların toplamıdır; sonuç yine <see cref="Money.Round"/> ile sabitlenir.
/// </summary>
public static class SettlementCalculator
{
    public static IReadOnlyList<HouseholdSettlement> Calculate(IEnumerable<CalcEntry> entries) =>
        entries.GroupBy(e => e.HouseholdId).OrderBy(g => g.Key)
            .Select(g => CalculateOne(g.Key, g)).ToList();

    public static HouseholdSettlement CalculateOne(Guid householdId, IEnumerable<CalcEntry> entries)
    {
        decimal carry = 0, milk = 0, charge = 0, payout = 0;
        foreach (var e in entries)
        {
            if (e.HouseholdId != householdId) throw new ArgumentException("Satır başka haneye ait.", nameof(entries));
            if (e.Amount < 0) throw new ArgumentException("Tutar negatif olamaz (yön ayrı alandır).", nameof(entries));
            var signed = e.Direction == LedgerDirection.Credit ? e.Amount : -e.Amount;
            switch (e.Category)
            {
                case LedgerCategory.CarryOver:
                case LedgerCategory.OpeningBalance: carry += signed; break;
                case LedgerCategory.MilkEarning: milk += signed; break;
                case LedgerCategory.ModuleCharge: charge += signed; break;
                case LedgerCategory.Payout: payout += signed; break;
                default: throw new ArgumentOutOfRangeException(nameof(entries), e.Category, "Bilinmeyen kategori.");
            }
        }

        var carryIn = Money.Round(carry);
        var milkEarnings = Money.Round(milk);
        var deductions = Money.Round(-charge);
        var payouts = Money.Round(-payout);
        var closing = Money.Round(carryIn + milkEarnings - deductions - payouts);
        return new HouseholdSettlement(householdId, carryIn, milkEarnings, deductions, payouts, closing);
    }

    /// <summary>Kapanış bakiyesi sıfır değilse devir kaydı planı (artı da eksi de devredilir); sıfırsa null.</summary>
    public static CarryOverPlan? PlanCarryOver(HouseholdSettlement s) =>
        s.ClosingBalance == 0 ? null
        : new CarryOverPlan(s.HouseholdId, s.ClosingBalance > 0 ? LedgerDirection.Credit : LedgerDirection.Debit, Math.Abs(s.ClosingBalance));

    /// <summary>İki hesap aynı mı (taslak ile kapanış anındaki yeniden hesap karşılaştırması)?</summary>
    public static bool SameFigures(HouseholdSettlement a, HouseholdSettlement b) =>
        a.HouseholdId == b.HouseholdId && a.CarryIn == b.CarryIn && a.MilkEarnings == b.MilkEarnings
        && a.Deductions == b.Deductions && a.Payouts == b.Payouts && a.ClosingBalance == b.ClosingBalance;
}
