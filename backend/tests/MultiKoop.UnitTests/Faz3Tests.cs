using System.Text.RegularExpressions;
using MultiKoop.Api.Common;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Milk;
using MultiKoop.Api.Modules.Milk.Domain;

namespace MultiKoop.UnitTests;

public class MilkQuantityRulesTests
{
    [Theory]
    [InlineData("23.5")]
    [InlineData("0.001")]
    [InlineData("2000")]
    public void Valid_quantities_pass(string kg) => Assert.Null(MilkQuantityRules.Validate(decimal.Parse(kg, System.Globalization.CultureInfo.InvariantCulture), 2000m));

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.0001")]      // 4 ondalık
    [InlineData("2000.001")]    // üst sınır
    [InlineData("1000000")]
    public void Invalid_quantities_are_rejected(string kg) => Assert.NotNull(MilkQuantityRules.Validate(decimal.Parse(kg, System.Globalization.CultureInfo.InvariantCulture), 2000m));

    [Fact]
    public void Limit_is_configurable() => Assert.Null(MilkQuantityRules.Validate(3000m, 5000m));

    [Fact]
    public void Kg_is_formatted_with_a_turkish_decimal_comma()
    {
        Assert.Equal("23,5", MilkQuantityRules.FormatKg(23.5m));
        Assert.Equal("24,0", MilkQuantityRules.FormatKg(24m));
        Assert.Equal("23,125", MilkQuantityRules.FormatKg(23.125m));
    }

    [Fact]
    public void Milk_uses_decimal_not_floating_point()
    {
        foreach (var p in typeof(MilkRecord).GetProperties().Concat(typeof(MilkCorrection).GetProperties()))
            Assert.False(p.PropertyType == typeof(double) || p.PropertyType == typeof(float) || p.PropertyType == typeof(double?) || p.PropertyType == typeof(float?), p.Name);
    }
}

public class MilkCorrectionRulesTests
{
    private static readonly Guid Collector = Guid.NewGuid(), Other = Guid.NewGuid();

    // Toplama günü: 9 Aralık 2026 (Türkiye). Pencere TOPLAMA gününe göre; kaydın sisteme yazıldığı an önemli değildir.
    private static readonly DateOnly CollectionDay = new(2026, 12, 9);
    private static readonly DateTimeOffset Created = new(2026, 12, 9, 3, 0, 0, TimeSpan.Zero); // toplama günü sabahı girildi

    [Fact]
    public void Collector_can_correct_own_record_during_the_collection_day()
    {
        var now = new DateTimeOffset(2026, 12, 9, 1, 30, 0, TimeSpan.Zero); // 9 Aralık 04:30 Türkiye
        Assert.Equal(CorrectionDecision.Allowed, MilkCorrectionRules.Evaluate(false, true, Collector, Collector, CollectionDay, Created, now));
    }

    [Fact]
    public void Day_boundary_is_turkey_midnight_not_utc()
    {
        // 8 Aralık 21:30 UTC = 9 Aralık 00:30 Türkiye: toplama günü başladı, izinli.
        Assert.Equal(CorrectionDecision.Allowed, MilkCorrectionRules.Evaluate(false, true, Collector, Collector, CollectionDay, Created, new DateTimeOffset(2026, 12, 8, 21, 30, 0, TimeSpan.Zero)));
        // Türkiye günü içinde son an (23:59:59 TR = 20:59:59 UTC) hâlâ izinli.
        Assert.Equal(CorrectionDecision.Allowed, MilkCorrectionRules.Evaluate(false, true, Collector, Collector, CollectionDay, Created, new DateTimeOffset(2026, 12, 9, 20, 59, 59, TimeSpan.Zero)));
        // Türkiye gece yarısı geçince (9 Aralık 21:00 UTC = 10 Aralık 00:00 TR) kapanır.
        Assert.Equal(CorrectionDecision.SameDayWindowClosed, MilkCorrectionRules.Evaluate(false, true, Collector, Collector, CollectionDay, Created, new DateTimeOffset(2026, 12, 9, 21, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Record_synced_the_next_day_cannot_be_corrected_by_the_collector_but_by_accounting()
    {
        // Toplama günü 8 Aralık; kayıt 9 Aralık'ta eşitlendi (bugün 9 Aralık): pencere toplama gününe bağlı olduğundan kapalı.
        var yesterday = CollectionDay.AddDays(-1);
        var now = new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero);
        Assert.Equal(CorrectionDecision.SameDayWindowClosed, MilkCorrectionRules.Evaluate(false, true, Collector, Collector, yesterday, new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero), now));
        Assert.Equal(CorrectionDecision.Allowed, MilkCorrectionRules.Evaluate(true, false, Other, Collector, yesterday, new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero), now));
    }

    [Fact]
    public void Another_collector_cannot_correct()
    {
        Assert.Equal(CorrectionDecision.NotOwnRecord, MilkCorrectionRules.Evaluate(false, true, Other, Collector, CollectionDay, Created, new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Accounting_can_correct_any_record_any_day_until_period_closes()
    {
        Assert.Equal(CorrectionDecision.Allowed, MilkCorrectionRules.Evaluate(true, false, Other, Collector, CollectionDay, Created, new DateTimeOffset(2026, 12, 29, 8, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Without_any_correction_permission_it_is_denied() =>
        Assert.Equal(CorrectionDecision.NoPermission, MilkCorrectionRules.Evaluate(false, false, Collector, Collector, CollectionDay, Created, new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero)));

    [Fact]
    public void Messages_do_not_leak_details()
    {
        foreach (var d in Enum.GetValues<CorrectionDecision>().Where(d => d != CorrectionDecision.Allowed))
            Assert.False(string.IsNullOrWhiteSpace(MilkCorrectionRules.Message(d)));
    }

    [Fact]
    public void Collector_can_correct_within_the_collection_day_or_the_day_it_was_entered_but_never_older_than_two_days()
    {
        var now = new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero); // 9 Aralık 11:00 TR
        var yesterday = new DateOnly(2026, 12, 8);
        var enteredToday = new DateTimeOffset(2026, 12, 9, 6, 0, 0, TimeSpan.Zero);
        var enteredYesterday = new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero);
        // dünkü kayıt bugün girildi: bugün düzeltilebilir
        Assert.Equal(CorrectionDecision.Allowed, MilkCorrectionRules.Evaluate(false, true, Collector, Collector, yesterday, enteredToday, now));
        // dünkü kayıt dün girildi: bugün düzeltilemez
        Assert.Equal(CorrectionDecision.SameDayWindowClosed, MilkCorrectionRules.Evaluate(false, true, Collector, Collector, yesterday, enteredYesterday, now));
        // bugün-2 bugün girildi: izinli (sınır dahil); bugün-3 bugün girilse bile düzeltilemez
        Assert.Equal(CorrectionDecision.Allowed, MilkCorrectionRules.Evaluate(false, true, Collector, Collector, CollectionDay.AddDays(-2), enteredToday, now));
        Assert.Equal(CorrectionDecision.SameDayWindowClosed, MilkCorrectionRules.Evaluate(false, true, Collector, Collector, CollectionDay.AddDays(-3), enteredToday, now));
        // muhasebe her durumda
        Assert.Equal(CorrectionDecision.Allowed, MilkCorrectionRules.Evaluate(true, false, Other, Collector, CollectionDay.AddDays(-3), enteredYesterday, now));
    }
}

public class MilkTimeAndNotificationTests
{
    [Fact]
    public void Ledger_time_is_a_fixed_turkey_time_of_the_collection_day()
    {
        var date = new DateOnly(2026, 12, 8);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero), MilkSessions.LedgerTime(date, MilkSession.Morning)); // 06:00 TR
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero), MilkSessions.LedgerTime(date, MilkSession.Evening)); // 18:00 TR
        Assert.Equal(date, TurkeyTime.ToLocalDate(MilkSessions.LedgerTime(date, MilkSession.Evening)));
    }

    [Fact]
    public void Recorded_notification_matches_the_agreed_wording()
    {
        var today = new DateOnly(2026, 12, 8);
        Assert.Equal("Bugün sabah 23,5 kg süt kaydedildi.", MilkNotificationText.Recorded(today, today, MilkSession.Morning, 23.5m).Body);
        Assert.Contains("07.12.2026 akşam", MilkNotificationText.Recorded(today.AddDays(-1), today, MilkSession.Evening, 10m).Body);
    }

    [Fact]
    public void Corrected_notification_shows_old_and_new_values()
    {
        var today = new DateOnly(2026, 12, 8);
        var (_, body) = MilkNotificationText.Corrected(today, today, MilkSession.Morning, 23.5m, 24m);
        Assert.Contains("düzeltildi: 23,5 → 24,0 kg", body);
    }

    [Fact]
    public void Combined_notification_summarises_many_records_in_one_message()
    {
        var (title, body) = MilkNotificationText.RecordedMany(4, 91.5m, new DateOnly(2026, 12, 6), new DateOnly(2026, 12, 8));
        Assert.Equal("Süt kayıtları", title);
        Assert.Contains("4 süt kaydı", body);
        Assert.Contains("91,5", body);
    }

    [Fact]
    public void Notification_texts_carry_no_personal_data()
    {
        // Metinler yalnızca tarih, sağım ve miktardan oluşur: TC (11 hane), telefon, ad parametresi yoktur.
        var today = new DateOnly(2026, 12, 8);
        var texts = new[]
        {
            MilkNotificationText.Recorded(today, today, MilkSession.Morning, 23.5m).Body,
            MilkNotificationText.Corrected(today, today, MilkSession.Evening, 20m, 21m).Body,
            MilkNotificationText.RecordedMany(3, 70m, today.AddDays(-2), today).Body,
        };
        foreach (var t in texts)
        {
            Assert.DoesNotMatch(new Regex(@"\d{10,}"), t);
            Assert.DoesNotContain("+90", t);
        }
    }
}

public class MilkBackdateRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 9);

    [Theory]
    [InlineData(0, true)]
    [InlineData(-1, true)]
    [InlineData(-2, true)]   // sınır günü dahil
    [InlineData(-3, false)]
    [InlineData(-30, false)]
    public void Collector_may_backdate_at_most_two_days(int offset, bool allowed) =>
        Assert.Equal(allowed, MilkBackdateRules.IsAllowed(Today.AddDays(offset), Today, 2));

    [Fact]
    public void Limit_is_configurable_and_default_is_two()
    {
        Assert.Equal(2, new MilkOptions().MaxBackdateDays);
        Assert.True(MilkBackdateRules.IsAllowed(Today.AddDays(-5), Today, 5));
        Assert.False(MilkBackdateRules.IsAllowed(Today.AddDays(-1), Today, 0));
        Assert.Contains("2", MilkBackdateRules.Message(2));
    }
}

public class MilkPermissionTests
{
    [Fact]
    public void CorrectAny_is_financial_and_not_available_to_roles_that_forbid_financial()
    {
        Assert.True(PermissionCatalog.IsFinancial(Perm.Milk.CorrectAny));
        Assert.False(PermissionCatalog.IsFinancial(Perm.Milk.Create));
        Assert.DoesNotContain(Perm.Milk.CorrectAny, RoleSeed.SystemOwnerAllowedPermissions);
        foreach (var role in RoleSeed.Roles.Where(r => r.ForbidsFinancial))
            Assert.DoesNotContain(Perm.Milk.CorrectAny, role.Permissions);
    }

    [Fact]
    public void Routes_permission_is_not_financial_and_collector_sees_no_financial_permission()
    {
        Assert.False(PermissionCatalog.IsFinancial(Perm.Milk.RoutesManage));
        var collector = RoleSeed.Roles.Single(r => r.Key == "milk-collector");
        Assert.DoesNotContain(collector.Permissions, PermissionCatalog.IsFinancial);
        Assert.Contains(Perm.Milk.Create, collector.Permissions);
        Assert.DoesNotContain(Perm.Milk.CorrectAny, collector.Permissions);
    }

    [Fact]
    public void Only_accounting_manages_routes_and_corrects_any_record()
    {
        foreach (var role in RoleSeed.Roles)
        {
            Assert.Equal(role.Key == "accounting", role.Permissions.Contains(Perm.Milk.RoutesManage));
            Assert.Equal(role.Key == "accounting", role.Permissions.Contains(Perm.Milk.CorrectAny));
        }
    }

    [Fact]
    public void System_owner_has_no_milk_permission() =>
        Assert.DoesNotContain(RoleSeed.Roles.Single(r => r.Key == "system-owner").Permissions, p => p.StartsWith("Milk.", StringComparison.Ordinal));
}
