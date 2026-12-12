using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Advance;
using MultiKoop.Api.Modules.Advance.Domain;
using MultiKoop.Api.Modules.Cash;
using MultiKoop.Api.Modules.Cash.Domain;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Services;
using MultiKoop.Api.Modules.Notifications;
using MultiKoop.Api.Modules.Shop;

namespace MultiKoop.UnitTests;

public class ShopRulesTests
{
    [Theory]
    [InlineData("0", false)]
    [InlineData("-5", false)]
    [InlineData("0.001", false)]
    [InlineData("12.345", false)]
    [InlineData("0.01", true)]
    [InlineData("1250.50", true)]
    [InlineData("1000000", true)]
    [InlineData("1000000.01", false)]
    public void Amount_must_be_positive_cents_within_the_limit(string value, bool ok) =>
        Assert.Equal(ok, ShopRules.ValidateAmount(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), 1_000_000m) is null);

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  ab  12 ", "AB 12")]
    [InlineData("f-001", "F-001")]
    public void Receipt_no_is_trimmed_collapsed_and_upper_cased(string? input, string? expected) =>
        Assert.Equal(expected, ShopRules.NormalizeReceiptNo(input));

    [Fact]
    public void Backdate_limit_is_inclusive_like_milk()
    {
        var today = new DateOnly(2026, 12, 12);
        Assert.True(ShopRules.IsBackdateAllowed(today, today, 2));
        Assert.True(ShopRules.IsBackdateAllowed(today.AddDays(-2), today, 2));
        Assert.False(ShopRules.IsBackdateAllowed(today.AddDays(-3), today, 2));
    }

    [Fact]
    public void Occurred_at_is_now_for_today_and_noon_turkey_time_for_past_days()
    {
        var now = new DateTimeOffset(2026, 12, 12, 9, 30, 0, TimeSpan.Zero); // TR 12:30
        Assert.Equal(now, ShopRules.OccurredAt(new DateOnly(2026, 12, 12), now));
        var past = ShopRules.OccurredAt(new DateOnly(2026, 12, 10), now);
        Assert.Equal(new DateOnly(2026, 12, 10), TurkeyTime.ToLocalDate(past));
        Assert.Equal(TurkeyTime.StartOfDay(new DateOnly(2026, 12, 10)).AddHours(12), past);
    }

    [Fact]
    public void Cashier_cancels_only_own_sale_on_the_same_turkey_day()
    {
        var me = Guid.NewGuid();
        var created = new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.Zero); // TR 11:00
        Assert.Equal(SaleCancelDecision.Allowed, ShopRules.EvaluateCancel(false, me, me, created, created.AddHours(10))); // TR 21:00 aynı gün
        Assert.Equal(SaleCancelDecision.SameDayWindowClosed, ShopRules.EvaluateCancel(false, me, me, created, created.AddHours(14))); // TR 01:00 ertesi gün
        Assert.Equal(SaleCancelDecision.NotOwnSale, ShopRules.EvaluateCancel(false, Guid.NewGuid(), me, created, created.AddHours(1)));
        Assert.Equal(SaleCancelDecision.Allowed, ShopRules.EvaluateCancel(true, Guid.NewGuid(), me, created, created.AddDays(20))); // muhasebe (ters kayıt yetkisi)
    }

    [Fact]
    public void Same_day_window_uses_turkey_midnight_not_utc()
    {
        var me = Guid.NewGuid();
        var created = new DateTimeOffset(2026, 12, 12, 20, 30, 0, TimeSpan.Zero); // TR 23:30
        Assert.Equal(SaleCancelDecision.Allowed, ShopRules.EvaluateCancel(false, me, me, created, created.AddMinutes(20))); // TR 23:50
        Assert.Equal(SaleCancelDecision.SameDayWindowClosed, ShopRules.EvaluateCancel(false, me, me, created, created.AddMinutes(40))); // TR 00:10 (UTC hâlâ aynı gün)
    }

    [Fact]
    public void Ledger_description_carries_receipt_and_text_within_the_limit()
    {
        Assert.Equal("Veresiye alışveriş", ShopRules.LedgerDescription(null, null));
        Assert.Equal("Veresiye alışveriş - Fiş A1: un", ShopRules.LedgerDescription("A1", " un "));
        Assert.True(ShopRules.LedgerDescription("A1", new string('x', 480)).Length <= 500);
    }
}

public class AdvanceRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("10.001", false)]
    [InlineData("0.01", true)]
    [InlineData("25000", true)]
    [InlineData("99999999", true)]
    [InlineData("100000001", false)]
    public void Advance_amount_has_no_business_limit_only_a_technical_one(string value, bool ok) =>
        Assert.Equal(ok, AdvanceRules.ValidateAmount(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), 100_000_000m) is null);

    [Fact]
    public void Expiry_is_fixed_at_approval_and_the_exact_deadline_is_already_expired()
    {
        var expires = AdvanceRules.ExpiresAt(T0, 7);
        Assert.Equal(T0.AddDays(7), expires);
        Assert.False(AdvanceRules.IsExpired(expires, expires.AddTicks(-1)));
        Assert.True(AdvanceRules.IsExpired(expires, expires));
        Assert.True(AdvanceRules.IsExpired(expires, expires.AddHours(1)));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public void Expiry_days_are_between_1_and_60(int days, bool ok) => Assert.Equal(ok, AdvanceRules.IsValidExpiryDays(days));

    [Fact]
    public void Only_approved_unexpired_advances_are_payable()
    {
        var expires = T0.AddDays(7);
        Assert.True(AdvanceRules.IsPayable(AdvanceStatus.Approved, expires, T0.AddDays(3)));
        Assert.False(AdvanceRules.IsPayable(AdvanceStatus.Approved, expires, expires));
        Assert.False(AdvanceRules.IsPayable(AdvanceStatus.Approved, null, T0));
        foreach (var s in new[] { AdvanceStatus.Requested, AdvanceStatus.Rejected, AdvanceStatus.Paid, AdvanceStatus.Cancelled, AdvanceStatus.Expired })
            Assert.False(AdvanceRules.IsPayable(s, expires, T0), s.ToString());
    }

    [Fact]
    public void Self_approval_is_flagged_when_approver_opened_the_request_or_it_is_their_own_household()
    {
        var approver = Guid.NewGuid();
        var otherUser = Guid.NewGuid();
        var household = Guid.NewGuid();
        var otherHousehold = Guid.NewGuid();
        Assert.True(AdvanceRules.IsSelfApproval(approver, approver, otherHousehold, household)); // talebi kendisi açtı
        Assert.True(AdvanceRules.IsSelfApproval(approver, otherUser, household, household)); // kendi hanesinin talebi (başkası açmış)
        Assert.True(AdvanceRules.IsSelfApproval(approver, approver, household, household));
        Assert.False(AdvanceRules.IsSelfApproval(approver, otherUser, otherHousehold, household));
        Assert.False(AdvanceRules.IsSelfApproval(approver, otherUser, null, household)); // hanesi olmayan personel
    }

    [Fact]
    public void State_machine_allows_only_the_documented_transitions()
    {
        var all = Enum.GetValues<AdvanceStatus>();
        var allowed = new HashSet<(AdvanceStatus, AdvanceStatus)>
        {
            (AdvanceStatus.Requested, AdvanceStatus.Approved), (AdvanceStatus.Requested, AdvanceStatus.Rejected), (AdvanceStatus.Requested, AdvanceStatus.Cancelled),
            (AdvanceStatus.Approved, AdvanceStatus.Paid), (AdvanceStatus.Approved, AdvanceStatus.Cancelled), (AdvanceStatus.Approved, AdvanceStatus.Expired),
        };
        foreach (var from in all)
            foreach (var to in all)
                Assert.Equal(allowed.Contains((from, to)), AdvanceRules.CanTransition(from, to));
    }

    [Fact]
    public void Paid_advance_cannot_be_cancelled_and_cancel_needs_requester_or_own_household()
    {
        var me = Guid.NewGuid();
        Assert.Equal(AdvanceCancelDecision.InvalidState, AdvanceRules.EvaluateCancel(AdvanceStatus.Paid, me, me, true));
        Assert.Equal(AdvanceCancelDecision.InvalidState, AdvanceRules.EvaluateCancel(AdvanceStatus.Expired, me, me, true));
        Assert.Equal(AdvanceCancelDecision.Allowed, AdvanceRules.EvaluateCancel(AdvanceStatus.Requested, me, me, false));
        Assert.Equal(AdvanceCancelDecision.Allowed, AdvanceRules.EvaluateCancel(AdvanceStatus.Approved, me, Guid.NewGuid(), true));
        Assert.Equal(AdvanceCancelDecision.NotAllowed, AdvanceRules.EvaluateCancel(AdvanceStatus.Requested, me, Guid.NewGuid(), false));
    }

    [Fact]
    public void Notification_texts_for_the_phone_never_leak_amount_and_in_app_texts_do()
    {
        // Push metni türden üretilir: tutar ve kişisel veri yok.
        foreach (var type in new[] { NotificationTypes.AdvanceApproved, NotificationTypes.AdvanceRejected, NotificationTypes.AdvanceExpired, NotificationTypes.AdvanceCancelled })
        {
            var (title, body) = PushText.For(type);
            Assert.DoesNotContain("TL", body);
            Assert.DoesNotMatch(@"\d", body);
            Assert.NotEqual(PushText.Fallback, (title, body));
        }
        var approved = AdvanceNotificationText.Approved(1250m, T0.AddDays(7));
        Assert.Contains("1.250,00 TL", approved.Body);
        Assert.Contains("19.12.2026", approved.Body);
        Assert.Contains("onaylandı", approved.Sms);
        // Red gerekçesi uygulama içinde görünür; SMS'e gerekçe yazılmaz.
        var rejected = AdvanceNotificationText.Rejected(500m, "Bakiye yetersiz");
        Assert.Contains("Bakiye yetersiz", rejected.Body);
        Assert.DoesNotContain("Bakiye yetersiz", rejected.Sms);
        Assert.All(new[] { approved.Sms, rejected.Sms, AdvanceNotificationText.Expired(1m).Sms, AdvanceNotificationText.CancelledByStaff(1m).Sms }, s => Assert.True(s.Length <= 300));
    }

    [Fact]
    public void Notice_sms_types_are_the_advance_types()
    {
        Assert.True(HouseholdNotifier.IsNoticeType(NotificationTypes.AdvanceApproved));
        Assert.True(HouseholdNotifier.IsNoticeType(NotificationTypes.AdvanceExpired));
        Assert.False(HouseholdNotifier.IsNoticeType(NotificationTypes.PinInvalidated));
        Assert.False(HouseholdNotifier.IsNoticeType(NotificationTypes.MilkRecorded));
    }
}

public class CashRulesTests
{
    [Fact]
    public void Expected_is_opening_plus_inflows_minus_outflows()
    {
        var movements = new (CashDirection, decimal)[]
        {
            (CashDirection.Out, 500m), (CashDirection.In, 120.50m), (CashDirection.Out, 250.25m), (CashDirection.In, 10m),
        };
        Assert.Equal(1000m + 120.50m + 10m - 500m - 250.25m, CashRules.Expected(1000m, movements));
        Assert.Equal(0m, CashRules.Expected(0m, []));
        Assert.Equal(-300m, CashRules.Expected(200m, [(CashDirection.Out, 500m)])); // negatif beklenen de hesaplanır (sayım farkı olarak görünür)
    }

    [Theory]
    [InlineData(1000, 1000, 0)]
    [InlineData(990, 1000, -10)]
    [InlineData(1015.5, 1000, 15.5)]
    public void Difference_is_counted_minus_expected(double counted, double expected, double diff) =>
        Assert.Equal((decimal)diff, CashRules.Difference((decimal)counted, (decimal)expected));

    [Theory]
    [InlineData("-1", false)]
    [InlineData("0", true)]
    [InlineData("100.005", false)]
    [InlineData("2500.75", true)]
    public void Opening_and_counted_amounts_cannot_be_negative(string value, bool ok) =>
        Assert.Equal(ok, CashRules.ValidateBalanceAmount(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), 100_000_000m) is null);

    [Theory]
    [InlineData("0", false)]
    [InlineData("-5", false)]
    [InlineData("0.01", true)]
    public void Movement_amount_must_be_positive(string value, bool ok) =>
        Assert.Equal(ok, CashRules.ValidateMovementAmount(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), 100_000_000m) is null);

    [Theory]
    [InlineData(null, false)]
    [InlineData("  ", false)]
    [InlineData("ab", false)]
    [InlineData("Kasa avansı", true)]
    public void Manual_movement_needs_a_description(string? description, bool ok) =>
        Assert.Equal(ok, CashRules.ValidateManualDescription(description) is null);

    [Fact]
    public void Manual_in_is_inflow_and_everything_else_outflow()
    {
        Assert.Equal(CashDirection.In, CashRules.DirectionOf(CashMovementType.ManualIn));
        Assert.Equal(CashDirection.Out, CashRules.DirectionOf(CashMovementType.ManualOut));
        Assert.Equal(CashDirection.Out, CashRules.DirectionOf(CashMovementType.AdvancePayout));
    }
}

public class LedgerSourceLabelTests
{
    [Fact]
    public void Entry_label_depends_on_the_source_module()
    {
        Assert.Equal("Veresiye alışveriş", LedgerLabels.EntryLabel(LedgerCategory.ModuleCharge, LedgerSources.Shop));
        Assert.Equal("Avans ödemesi", LedgerLabels.EntryLabel(LedgerCategory.Payout, LedgerSources.Advance));
        Assert.Equal("Çiftçiye ödeme", LedgerLabels.EntryLabel(LedgerCategory.Payout, LedgerSources.Settlement)); // hakediş ödemesi etiketi değişmez
        Assert.Equal("Modül kesintisi", LedgerLabels.EntryLabel(LedgerCategory.ModuleCharge, LedgerSources.Feed));
        Assert.Equal("Süt alacağı", LedgerLabels.EntryLabel(LedgerCategory.MilkEarning, LedgerSources.Milk));
    }
}
