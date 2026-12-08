using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Settlement;
using static MultiKoop.Api.Modules.Ledger.Domain.LedgerCategory;
using static MultiKoop.Api.Modules.Ledger.Domain.LedgerDirection;

namespace MultiKoop.UnitTests;

public class SettlementCalculatorTests
{
    private static readonly Guid H1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid H2 = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private static CalcEntry E(Guid h, LedgerCategory c, LedgerDirection d, decimal amount) => new(h, c, d, amount);

    [Fact]
    public void Closing_is_milk_minus_deductions_plus_carry_minus_payouts()
    {
        var s = SettlementCalculator.CalculateOne(H1,
        [
            E(H1, CarryOver, Credit, 500m), E(H1, MilkEarning, Credit, 10_000m), E(H1, ModuleCharge, Debit, 2_500m),
            E(H1, ModuleCharge, Debit, 1_000m), E(H1, Payout, Debit, 3_000m),
        ]);
        Assert.Equal(500m, s.CarryIn);
        Assert.Equal(10_000m, s.MilkEarnings);
        Assert.Equal(3_500m, s.Deductions);
        Assert.Equal(3_000m, s.Payouts);
        Assert.Equal(4_000m, s.ClosingBalance); // 10000 - 3500 + 500 - 3000
    }

    [Fact]
    public void Negative_carry_and_deductions_beyond_milk_give_negative_closing()
    {
        var s = SettlementCalculator.CalculateOne(H1, [E(H1, CarryOver, Debit, 700m), E(H1, MilkEarning, Credit, 1_000m), E(H1, ModuleCharge, Debit, 2_000m)]);
        Assert.Equal(-700m, s.CarryIn);
        Assert.Equal(-1_700m, s.ClosingBalance);
    }

    [Fact]
    public void Opening_balance_counts_like_carry_in_in_both_directions()
    {
        var debt = SettlementCalculator.CalculateOne(H1, [E(H1, OpeningBalance, Debit, 300m)]);
        var credit = SettlementCalculator.CalculateOne(H1, [E(H1, OpeningBalance, Credit, 300m)]);
        Assert.Equal(-300m, debt.CarryIn);
        Assert.Equal(-300m, debt.ClosingBalance);
        Assert.Equal(300m, credit.ClosingBalance);
    }

    [Fact]
    public void Reversals_net_against_their_own_bucket()
    {
        // 1000 TL kesinti ters çevrildi: kesinti 0; süt 800 alacağı 800 ters borçla sıfırlandı.
        var s = SettlementCalculator.CalculateOne(H1,
        [
            E(H1, ModuleCharge, Debit, 1_000m), E(H1, ModuleCharge, Credit, 1_000m),
            E(H1, MilkEarning, Credit, 800m), E(H1, MilkEarning, Debit, 800m),
            E(H1, MilkEarning, Credit, 900m),
        ]);
        Assert.Equal(0m, s.Deductions);
        Assert.Equal(900m, s.MilkEarnings);
        Assert.Equal(900m, s.ClosingBalance);
    }

    [Fact]
    public void Reversed_payout_returns_the_money_to_the_balance()
    {
        var s = SettlementCalculator.CalculateOne(H1, [E(H1, MilkEarning, Credit, 1_000m), E(H1, Payout, Debit, 600m), E(H1, Payout, Credit, 600m)]);
        Assert.Equal(0m, s.Payouts);
        Assert.Equal(1_000m, s.ClosingBalance);
    }

    [Fact]
    public void Partial_payment_leaves_positive_remainder_that_is_carried_forward()
    {
        var s = SettlementCalculator.CalculateOne(H1, [E(H1, MilkEarning, Credit, 5_000m), E(H1, Payout, Debit, 2_000m)]);
        Assert.Equal(3_000m, s.ClosingBalance);
        var plan = SettlementCalculator.PlanCarryOver(s)!;
        Assert.Equal(new CarryOverPlan(H1, Credit, 3_000m), plan);
    }

    [Fact]
    public void Negative_closing_is_carried_as_a_debit_and_zero_is_not_carried()
    {
        Assert.Equal(new CarryOverPlan(H1, Debit, 120.50m),
            SettlementCalculator.PlanCarryOver(SettlementCalculator.CalculateOne(H1, [E(H1, ModuleCharge, Debit, 120.50m)])));
        Assert.Null(SettlementCalculator.PlanCarryOver(SettlementCalculator.CalculateOne(H1, [E(H1, MilkEarning, Credit, 10m), E(H1, ModuleCharge, Debit, 10m)])));
    }

    [Fact]
    public void Empty_input_gives_zero_and_no_households()
    {
        Assert.Empty(SettlementCalculator.Calculate([]));
        var s = SettlementCalculator.CalculateOne(H1, []);
        Assert.Equal(new HouseholdSettlement(H1, 0, 0, 0, 0, 0), s);
    }

    [Fact]
    public void Households_are_calculated_independently_and_deterministically_ordered()
    {
        var result = SettlementCalculator.Calculate(
        [
            E(H2, MilkEarning, Credit, 50m), E(H1, MilkEarning, Credit, 10m), E(H2, ModuleCharge, Debit, 20m), E(H1, Payout, Debit, 4m),
        ]);
        Assert.Equal([H1, H2], result.Select(r => r.HouseholdId));
        Assert.Equal(6m, result[0].ClosingBalance);
        Assert.Equal(30m, result[1].ClosingBalance);
    }

    [Fact]
    public void Sums_keep_cent_precision_without_binary_float_drift()
    {
        var entries = Enumerable.Range(0, 1000).Select(_ => E(H1, MilkEarning, Credit, 0.10m)).ToList();
        Assert.Equal(100.00m, SettlementCalculator.CalculateOne(H1, entries).MilkEarnings);
    }

    [Fact]
    public void Rejects_foreign_household_rows_and_negative_amounts()
    {
        Assert.Throws<ArgumentException>(() => SettlementCalculator.CalculateOne(H1, [E(H2, MilkEarning, Credit, 1m)]));
        Assert.Throws<ArgumentException>(() => SettlementCalculator.CalculateOne(H1, [E(H1, MilkEarning, Credit, -1m)]));
    }

    [Fact]
    public void SameFigures_detects_any_difference()
    {
        var a = new HouseholdSettlement(H1, 1, 2, 3, 4, 5);
        Assert.True(SettlementCalculator.SameFigures(a, a with { }));
        Assert.False(SettlementCalculator.SameFigures(a, a with { Payouts = 4.01m }));
        Assert.False(SettlementCalculator.SameFigures(a, a with { HouseholdId = H2 }));
    }

    [Fact]
    public void Line_rounding_is_cents_per_line_away_from_zero()
    {
        // Satır bazında yuvarlama: üç satır 0,005 ayrı ayrı 0,01 olur (toplamı yuvarlamak 0,02 verirdi).
        Assert.Equal(0.01m, Money.LineAmount(1m, 0.005m));
        Assert.Equal(0.03m, Enumerable.Range(0, 3).Sum(_ => Money.LineAmount(1m, 0.005m)));
        Assert.Equal(0.02m, Money.Round(0.015m));
        Assert.Equal(-0.02m, Money.Round(-0.015m));
        Assert.Equal(0.03m, Money.Round(0.025m)); // banker's (0,02) değil, sıfırdan uzağa (0,03)
        Assert.Equal(7_400.00m, Money.LineAmount(400m, 18.50m));
        Assert.Equal(123.46m, Money.LineAmount(123.456m, 1m));
    }

    [Fact]
    public void IsCents_accepts_two_decimals_only()
    {
        Assert.True(Money.IsCents(10m));
        Assert.True(Money.IsCents(10.25m));
        Assert.False(Money.IsCents(10.255m));
    }
}
