using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Services;
using MultiKoop.Api.Modules.Notifications;
using MultiKoop.Api.Modules.Reservations;
using MultiKoop.Api.Modules.Reservations.Domain;

namespace MultiKoop.UnitTests;

/// <summary>Saf rezervasyon kuralları (DB'siz). Saatler Türkiye saatiyle (+03:00) yazılır.</summary>
public class ReservationRulesTests
{
    private static DateTimeOffset Tr(string local) => new(DateTime.Parse(local, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromHours(3));

    // Sabit "şimdi": 10 Ocak 2027 Pazar 09:10 (Türkiye)
    private static readonly DateTimeOffset Now = Tr("2027-01-10 09:10");

    [Theory]
    [InlineData("2027-01-10 14:00", "2027-01-10 18:00", null)]
    [InlineData("2027-01-10 14:30", "2027-01-10 16:00", null)] // yarım saat adımı
    [InlineData("2027-01-10 22:00", "2027-01-11 02:00", null)] // gece yarısını aşar
    [InlineData("2027-01-10 14:00", "2027-01-11 14:00", null)] // tam 24 saat
    [InlineData("2027-01-10 14:15", "2027-01-10 16:00", "reservation_invalid_time")] // adım dışı başlangıç
    [InlineData("2027-01-10 14:00", "2027-01-10 15:45", "reservation_invalid_time")] // adım dışı bitiş
    [InlineData("2027-01-10 14:00", "2027-01-10 14:30", "reservation_invalid_time")] // 1 saatten kısa
    [InlineData("2027-01-10 14:00", "2027-01-10 14:00", "reservation_invalid_time")]
    [InlineData("2027-01-10 16:00", "2027-01-10 14:00", "reservation_invalid_time")] // bitiş başlangıçtan önce
    [InlineData("2027-01-10 14:00", "2027-01-11 14:30", "reservation_invalid_time")] // 24 saatten uzun
    [InlineData("2027-01-10 09:00", "2027-01-10 11:00", "reservation_invalid_time")] // geçmiş (09:10'dan önce)
    [InlineData("2027-01-10 09:30", "2027-01-10 11:00", null)] // şimdiden sonraki ilk adım
    public void Slot_rules(string start, string end, string? expectedCode) =>
        Assert.Equal(expectedCode, ReservationRules.ValidateSlot(Tr(start), Tr(end), Now, 30)?.Code);

    [Fact]
    public void Horizon_is_inclusive_of_the_last_allowed_start_and_rejects_beyond()
    {
        var limit = Now.AddDays(30); // 09 Şubat 09:10
        Assert.Null(ReservationRules.ValidateSlot(Tr("2027-02-09 09:00"), Tr("2027-02-09 11:00"), Now, 30));
        Assert.Equal("reservation_invalid_time", ReservationRules.ValidateSlot(Tr("2027-02-09 09:30"), Tr("2027-02-09 11:00"), Now, 30)?.Code);
        Assert.True(limit > Tr("2027-02-09 09:00"));
    }

    [Fact]
    public void Step_is_judged_in_turkey_time_not_utc_or_other_offsets()
    {
        Assert.True(ReservationRules.IsOnStep(new DateTimeOffset(2027, 1, 10, 11, 00, 0, TimeSpan.Zero))); // 14:00 TR
        Assert.True(ReservationRules.IsOnStep(new DateTimeOffset(2027, 1, 10, 14, 00, 0, TimeSpan.FromHours(1)))); // 16:00 TR
        Assert.True(ReservationRules.IsOnStep(new DateTimeOffset(2027, 7, 10, 11, 30, 0, TimeSpan.Zero))); // yazın da +03 (geçiş yok)
        Assert.False(ReservationRules.IsOnStep(new DateTimeOffset(2027, 1, 10, 11, 15, 0, TimeSpan.Zero)));
        Assert.False(ReservationRules.IsOnStep(new DateTimeOffset(2027, 1, 10, 11, 0, 30, TimeSpan.Zero))); // saniye
        // Yarım saatlik ofseti olan bir istemci (örn. +05:30) 14:00 yerel = 11:30 TR: adım dışı DEĞİL, ama 14:15 yerel = 11:45 TR adım dışıdır.
        Assert.True(ReservationRules.IsOnStep(new DateTimeOffset(2027, 1, 10, 14, 0, 0, TimeSpan.FromHours(5.5))));
        Assert.False(ReservationRules.IsOnStep(new DateTimeOffset(2027, 1, 10, 14, 15, 0, TimeSpan.FromHours(5.5))));
    }

    [Theory]
    [InlineData(4, 4, false)]
    [InlineData(4.5, 4, true)]
    [InlineData(1, 4, false)]
    [InlineData(24, 24, false)]
    public void Max_hours_is_an_upper_bound_inclusive(double hours, double max, bool exceeds) =>
        Assert.Equal(exceeds, ReservationRules.ExceedsMaxHours((decimal)hours, (decimal)max));

    [Fact]
    public void No_machine_limit_means_no_restriction()
    {
        Assert.False(ReservationRules.ExceedsMaxHours(24m, null));
        var limits = ReservationRules.LimitsFor(ResourceKind.Machine, new ReservationSettingsValues(4m, 240, 30, 12), null, null);
        Assert.Null(limits.MaxHours);
        Assert.Null(limits.MinGapHours);
        var water = ReservationRules.LimitsFor(ResourceKind.Well, new ReservationSettingsValues(4m, 240, 30, 12), 99m, 1); // kuyuda makine alanları yok sayılır
        Assert.Equal((4m, 240), (water.MaxHours, water.MinGapHours));
    }

    [Theory]
    // mevcut: 10 Oca 14:00-18:00 ; ara süresi 240 saat (10 gün)
    [InlineData("2027-01-20 18:00", "2027-01-20 20:00", false)] // mevcut bitişinden tam 10 gün sonra: serbest
    [InlineData("2027-01-20 17:30", "2027-01-20 20:00", true)] // 30 dk eksik
    [InlineData("2027-01-12 08:00", "2027-01-12 10:00", true)] // 2 gün sonra
    [InlineData("2027-01-10 18:00", "2027-01-10 19:00", true)] // hemen ardından
    [InlineData("2027-01-10 15:00", "2027-01-10 16:00", true)] // iç içe (çakışma da ihlal)
    public void Gap_is_measured_from_the_end_of_the_earlier_one_forward(string start, string end, bool violates) =>
        Assert.Equal(violates, ReservationRules.ViolatesGap(Tr(start), Tr(end), Tr("2027-01-10 14:00"), Tr("2027-01-10 18:00"), 240));

    [Theory]
    // mevcut: 30 Oca 08:00-10:00 (İLERİ yönde); yeni aralık ondan en az 10 gün önce bitmeli
    [InlineData("2027-01-20 06:00", "2027-01-20 08:00", false)] // yeni bitiş + 10 gün = 30 Oca 08:00: tam sınır serbest
    [InlineData("2027-01-20 06:30", "2027-01-20 08:30", true)]
    [InlineData("2027-01-27 08:00", "2027-01-27 10:00", true)]
    [InlineData("2027-01-15 08:00", "2027-01-15 10:00", false)] // 15 gün önce: serbest
    [InlineData("2027-01-10 14:00", "2027-01-10 16:00", false)]
    public void Gap_is_also_enforced_against_a_later_existing_reservation(string start, string end, bool violates) =>
        Assert.Equal(violates, ReservationRules.ViolatesGap(Tr(start), Tr(end), Tr("2027-01-30 08:00"), Tr("2027-01-30 10:00"), 240));

    [Fact]
    public void Zero_gap_only_forbids_overlap()
    {
        Assert.False(ReservationRules.ViolatesGap(Tr("2027-01-10 18:00"), Tr("2027-01-10 19:00"), Tr("2027-01-10 14:00"), Tr("2027-01-10 18:00"), 0));
        Assert.True(ReservationRules.ViolatesGap(Tr("2027-01-10 17:00"), Tr("2027-01-10 19:00"), Tr("2027-01-10 14:00"), Tr("2027-01-10 18:00"), 0));
    }

    [Theory]
    [InlineData(ReservationStatus.Pending, true)]
    [InlineData(ReservationStatus.Approved, true)]
    [InlineData(ReservationStatus.Completed, true)]
    [InlineData(ReservationStatus.Cancelled, false)]
    [InlineData(ReservationStatus.Rejected, false)]
    [InlineData(ReservationStatus.Expired, false)]
    [InlineData(ReservationStatus.NotUsed, false)]
    public void Only_live_or_used_reservations_count_for_the_gap(ReservationStatus status, bool counts) =>
        Assert.Equal(counts, ReservationRules.CountsForGap(status));

    [Fact]
    public void Pending_past_its_start_is_stale_and_does_not_hold_the_slot()
    {
        var start = Tr("2027-01-10 14:00");
        Assert.False(ReservationRules.IsStalePending(ReservationStatus.Pending, start, start.AddTicks(-1)));
        Assert.True(ReservationRules.IsStalePending(ReservationStatus.Pending, start, start)); // başlama anında düşer
        Assert.False(ReservationRules.IsStalePending(ReservationStatus.Approved, start, start.AddHours(5)));
        Assert.True(ReservationRules.HoldsSlotNow(ReservationStatus.Approved, start, start.AddHours(5)));
        Assert.False(ReservationRules.HoldsSlotNow(ReservationStatus.Pending, start, start.AddHours(1)));
        Assert.True(ReservationRules.HoldsSlotNow(ReservationStatus.Pending, start, start.AddHours(-1)));
        Assert.False(ReservationRules.HoldsSlotNow(ReservationStatus.Completed, start, start.AddHours(-1)));
    }

    [Theory]
    // durum, başlangıçtan kaç saat önce, çiftçi(.Own+kendi hane), talebi açan, onaylayan  ->  karar
    [InlineData(ReservationStatus.Pending, 1, true, false, false, ReservationCancelDecision.Allowed)] // beklemedeki: her zaman
    [InlineData(ReservationStatus.Approved, 12.5, true, false, false, ReservationCancelDecision.Allowed)]
    [InlineData(ReservationStatus.Approved, 12.0, true, false, false, ReservationCancelDecision.TooLate)] // tam 12 saat: "fazla" değil
    [InlineData(ReservationStatus.Approved, 3, true, false, false, ReservationCancelDecision.TooLate)]
    [InlineData(ReservationStatus.Approved, 3, true, false, true, ReservationCancelDecision.AllowedAsStaff)] // çalışan olarak gerekçeyle
    [InlineData(ReservationStatus.Approved, 1, false, false, true, ReservationCancelDecision.AllowedAsStaff)]
    [InlineData(ReservationStatus.Pending, 1, false, false, true, ReservationCancelDecision.AllowedAsStaff)]
    [InlineData(ReservationStatus.Pending, 1, false, true, false, ReservationCancelDecision.Allowed)] // talebi açan personel
    [InlineData(ReservationStatus.Approved, 30, false, true, false, ReservationCancelDecision.NotAllowed)] // yalnızca talep izni olan onaylıyı iptal edemez
    [InlineData(ReservationStatus.Approved, 30, false, false, false, ReservationCancelDecision.NotAllowed)]
    [InlineData(ReservationStatus.Completed, 30, true, false, true, ReservationCancelDecision.InvalidState)]
    [InlineData(ReservationStatus.Cancelled, 30, true, false, true, ReservationCancelDecision.InvalidState)]
    [InlineData(ReservationStatus.NotUsed, 30, true, false, true, ReservationCancelDecision.InvalidState)]
    public void Cancel_rules(ReservationStatus status, double hoursBeforeStart, bool farmer, bool requester, bool approver, ReservationCancelDecision expected)
    {
        var now = Tr("2027-01-10 09:00");
        var start = now.AddHours(hoursBeforeStart);
        Assert.Equal(expected, ReservationRules.EvaluateCancel(status, start, now, 12, farmer, requester, approver));
    }

    [Fact]
    public void Status_transitions_are_a_single_table()
    {
        Assert.True(ReservationRules.CanTransition(ReservationStatus.Pending, ReservationStatus.Approved));
        Assert.True(ReservationRules.CanTransition(ReservationStatus.Approved, ReservationStatus.Completed));
        Assert.True(ReservationRules.CanTransition(ReservationStatus.Completed, ReservationStatus.NotUsed));
        Assert.False(ReservationRules.CanTransition(ReservationStatus.Pending, ReservationStatus.Completed));
        Assert.False(ReservationRules.CanTransition(ReservationStatus.Pending, ReservationStatus.NotUsed));
        Assert.False(ReservationRules.CanTransition(ReservationStatus.NotUsed, ReservationStatus.Completed));
        Assert.False(ReservationRules.CanTransition(ReservationStatus.Rejected, ReservationStatus.Approved));
        Assert.False(ReservationRules.CanTransition(ReservationStatus.Completed, ReservationStatus.Cancelled));
    }

    [Fact]
    public void Self_approval_flags_the_requester_or_the_own_household()
    {
        var me = Guid.NewGuid(); var other = Guid.NewGuid(); var h = Guid.NewGuid();
        Assert.True(ReservationRules.IsSelfApproval(me, me, null, h));
        Assert.True(ReservationRules.IsSelfApproval(me, other, h, h));
        Assert.False(ReservationRules.IsSelfApproval(me, other, Guid.NewGuid(), h));
        Assert.False(ReservationRules.IsSelfApproval(me, other, null, h));
    }

    [Theory]
    // rezervasyon 10 Oca 14:00-18:00; şimdi 10 Oca 20:00 (Türkiye)
    [InlineData("2027-01-10 14:00", 4.0, null)]
    [InlineData("2027-01-10 14:00", 5.5, null)] // gerçek süre rezervasyondan uzun olabilir
    [InlineData("2027-01-10 13:30", 2.0, null)] // erken başlamış
    [InlineData("2027-01-10 14:00", 0.5, null)]
    [InlineData("2027-01-10 14:00", 0.0, "reservation_invalid_usage")]
    [InlineData("2027-01-10 14:00", 24.5, "reservation_invalid_usage")]
    [InlineData("2027-01-10 14:00", 1.25, "reservation_invalid_usage")] // yarım saat adımı değil
    [InlineData("2027-01-10 14:10", 1.0, "reservation_invalid_usage")]
    [InlineData("2027-01-10 19:00", 2.0, "reservation_invalid_usage")] // bitiş gelecekte
    [InlineData("2027-01-10 19:30", 0.5, null)] // bitiş tam şimdi: olur
    [InlineData("2027-01-10 21:00", 1.0, "reservation_invalid_usage")] // başlangıç gelecekte
    [InlineData("2027-01-08 14:00", 1.0, "reservation_invalid_usage")] // rezervasyondan 24 saatten fazla önce
    public void Actual_usage_rules(string actualStart, double hours, string? code) =>
        Assert.Equal(code, ReservationRules.ValidateActual(Tr("2027-01-10 14:00"), Tr("2027-01-10 18:00"), Tr(actualStart), (decimal)hours, Tr("2027-01-10 20:00"))?.Code);

    [Fact]
    public void Usage_cannot_be_entered_before_the_reservation_starts()
    {
        var error = ReservationRules.ValidateActual(Tr("2027-01-10 14:00"), Tr("2027-01-10 18:00"), Tr("2027-01-10 13:00"), 1m, Tr("2027-01-10 13:59"));
        Assert.Equal(ApiErrorCodes.ReservationNotStarted, error?.Code);
        Assert.True(ReservationRules.CanMarkNotUsed(Tr("2027-01-10 14:00"), Tr("2027-01-10 14:00")));
        Assert.False(ReservationRules.CanMarkNotUsed(Tr("2027-01-10 14:00"), Tr("2027-01-10 13:59")));
    }

    [Fact]
    public void Hours_are_exact_decimals()
    {
        Assert.Equal(2.5m, ReservationRules.HoursOf(Tr("2027-01-10 22:00"), Tr("2027-01-11 00:30")));
        Assert.Equal(Tr("2027-01-10 16:30"), ReservationRules.ActualEnd(Tr("2027-01-10 14:00"), 2.5m));
    }

    [Theory]
    [InlineData(4, 240, 30, 12, true)]
    [InlineData(0.5, 240, 30, 12, false)]
    [InlineData(4.25, 240, 30, 12, false)]
    [InlineData(25, 240, 30, 12, false)]
    [InlineData(4, -1, 30, 12, false)]
    [InlineData(4, 0, 30, 12, true)]
    [InlineData(4, 240, 0, 12, false)]
    [InlineData(4, 240, 366, 12, false)]
    [InlineData(4, 240, 30, -1, false)]
    public void Settings_validation(double max, int gap, int horizon, int cancel, bool ok) =>
        Assert.Equal(ok, ReservationRules.ValidateSettings((decimal)max, gap, horizon, cancel) is null);

    [Fact]
    public void Machine_limits_are_optional_but_validated_when_given()
    {
        Assert.Null(ReservationRules.ValidateMachineLimits(null, null));
        Assert.Null(ReservationRules.ValidateMachineLimits(8m, 24));
        Assert.NotNull(ReservationRules.ValidateMachineLimits(0.5m, null));
        Assert.NotNull(ReservationRules.ValidateMachineLimits(30m, null));
        Assert.NotNull(ReservationRules.ValidateMachineLimits(null, -1));
    }

    [Fact]
    public void Range_text_is_in_turkey_time_and_handles_midnight()
    {
        Assert.Equal("12.01.2027 14:00-18:00", ReservationNotificationText.FormatRange(Tr("2027-01-12 14:00"), Tr("2027-01-12 18:00")));
        Assert.Equal("12.01.2027 22:00 - 13.01.2027 02:00", ReservationNotificationText.FormatRange(Tr("2027-01-12 22:00"), Tr("2027-01-13 02:00")));
        Assert.Equal("12.01.2027 14:00-18:00", ReservationNotificationText.FormatRange(new DateTimeOffset(2027, 1, 12, 11, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 12, 15, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Approval_sms_names_the_resource_date_and_time_and_shows_both_when_changed()
    {
        var plain = ReservationNotificationText.Approved("Kuyu 3", Tr("2027-01-12 14:00"), Tr("2027-01-12 18:00"), Tr("2027-01-12 14:00"), Tr("2027-01-12 18:00"), null);
        Assert.Contains("Kuyu 3", plain.Sms);
        Assert.Contains("12.01.2027 14:00-18:00", plain.Sms);
        Assert.DoesNotContain("talep", plain.Sms);
        var changed = ReservationNotificationText.Approved("Kuyu 3", Tr("2027-01-12 16:00"), Tr("2027-01-12 20:00"), Tr("2027-01-12 14:00"), Tr("2027-01-12 18:00"), null);
        Assert.Contains("12.01.2027 16:00-20:00", changed.Sms);
        Assert.Contains("12.01.2027 14:00-18:00", changed.Sms); // eski saat
        var moved = ReservationNotificationText.Approved("Kuyu 4", Tr("2027-01-12 14:00"), Tr("2027-01-12 18:00"), Tr("2027-01-12 14:00"), Tr("2027-01-12 18:00"), "Kuyu 3");
        Assert.Contains("Kuyu 3", moved.Sms);
        Assert.Contains("Kuyu 4", moved.Sms);
        Assert.True(changed.Sms.Length <= 300);
    }

    [Fact]
    public void Reasons_appear_only_in_the_in_app_text_never_in_sms_or_push()
    {
        var rejected = ReservationNotificationText.Rejected("Kuyu 3", Tr("2027-01-12 14:00"), Tr("2027-01-12 18:00"), "Havuz bakımda GİZLİGEREKÇE");
        Assert.Contains("GİZLİGEREKÇE", rejected.Body);
        Assert.DoesNotContain("GİZLİGEREKÇE", rejected.Sms);
        var cancelled = ReservationNotificationText.CancelledByStaff("Kuyu 3", Tr("2027-01-12 14:00"), Tr("2027-01-12 18:00"), "Arıza GİZLİGEREKÇE");
        Assert.Contains("GİZLİGEREKÇE", cancelled.Body);
        Assert.DoesNotContain("GİZLİGEREKÇE", cancelled.Sms);
        foreach (var type in new[] { NotificationTypes.ReservationApproved, NotificationTypes.ReservationRejected, NotificationTypes.ReservationCancelled, NotificationTypes.ReservationExpired,
                     NotificationTypes.ReservationOperatorAssigned, NotificationTypes.ReservationOperatorReleased })
        {
            var (title, body) = PushText.For(type);
            Assert.DoesNotMatch(@"\d", title + body); // saat/tarih/kişisel veri yok
            Assert.NotEqual(PushText.Fallback, (title, body));
        }
    }

    [Fact]
    public void Reservation_notices_use_the_notice_sms_quota_but_operator_types_are_in_app_only_texts()
    {
        Assert.True(HouseholdNotifier.IsNoticeType(NotificationTypes.ReservationApproved));
        Assert.True(HouseholdNotifier.IsNoticeType(NotificationTypes.ReservationExpired));
        Assert.False(HouseholdNotifier.IsNoticeType(NotificationTypes.MilkRecorded));
    }

    [Fact]
    public void Water_and_machine_charges_are_not_reversible_through_the_general_path()
    {
        Assert.False(LedgerReversibility.CanReverseGenerally(LedgerCategory.ModuleCharge, LedgerSources.Water, false, false, false));
        Assert.False(LedgerReversibility.CanReverseGenerally(LedgerCategory.ModuleCharge, LedgerSources.Machine, false, false, false));
        Assert.True(LedgerReversibility.CanReverseGenerally(LedgerCategory.ModuleCharge, LedgerSources.Feed, false, false, false));
        Assert.Equal("Su kullanımı", LedgerLabels.EntryLabel(LedgerCategory.ModuleCharge, LedgerSources.Water));
        Assert.Equal("Makine hizmeti", LedgerLabels.EntryLabel(LedgerCategory.ModuleCharge, LedgerSources.Machine));
    }

    [Theory]
    // rezervasyon 14:00-18:00; "şimdi" 20 gün sonra: bitişten 24 saat sonrası sınırdır
    [InlineData("2027-01-11 18:00", 1.0, null)] // tam 24 saat sonra serbest
    [InlineData("2027-01-11 18:30", 1.0, "reservation_invalid_usage")]
    [InlineData("2027-01-15 10:00", 1.0, "reservation_invalid_usage")]
    public void Actual_start_has_an_upper_bound_relative_to_the_reservation_end(string actualStart, double hours, string? code) =>
        Assert.Equal(code, ReservationRules.ValidateActual(Tr("2027-01-10 14:00"), Tr("2027-01-10 18:00"), Tr(actualStart), (decimal)hours, Tr("2027-01-30 20:00"))?.Code);

    [Theory]
    // eski aşım: süre 6 saat, ara eksiği 48 saat, açık iş 3; yeni ihlal -> eski gerekçe korunur mu
    [InlineData(true, false, false, 6.0, 0.0, 0, true, false, false, 6.0, 0.0, 0, true)] // aynı tür, aynı şiddet
    [InlineData(true, false, false, 6.0, 0.0, 0, true, false, false, 5.0, 0.0, 0, true)] // süre kısaldı
    [InlineData(true, false, false, 6.0, 0.0, 0, true, false, false, 6.5, 0.0, 0, false)] // süre uzadı
    [InlineData(true, false, false, 6.0, 0.0, 0, false, true, false, 3.0, 24.0, 0, false)] // yeni tür (ara süresi)
    [InlineData(true, true, false, 6.0, 48.0, 0, true, false, false, 6.0, 0.0, 0, true)] // eski ikisi, yeni biri: alt küme
    [InlineData(true, true, false, 6.0, 48.0, 0, true, true, false, 6.0, 49.0, 0, false)] // ara eksiği büyüdü
    [InlineData(false, false, true, 0.0, 0.0, 3, false, false, true, 0.0, 0.0, 4, false)] // açık iş sayısı arttı
    [InlineData(false, false, true, 0.0, 0.0, 3, false, false, true, 0.0, 0.0, 3, true)]
    public void An_old_override_reason_is_kept_only_for_the_same_or_smaller_violation(
        bool oMax, bool oGap, bool oOpen, double oHours, double oShort, int oCount, bool nMax, bool nGap, bool nOpen, double nHours, double nShort, int nCount, bool kept) =>
        Assert.Equal(kept, ReservationRules.CanKeepOldOverride(oMax, oGap, oOpen, (decimal)oHours, (decimal)oShort, oCount, nMax, nGap, nOpen, (decimal)nHours, (decimal)nShort, nCount));

    [Fact]
    public void Gap_shortfall_measures_how_far_below_the_required_gap_the_new_range_is()
    {
        // mevcut 14:00-18:00, ara süresi 240 saat
        Assert.Equal(0m, ReservationRules.GapShortfallHours(Tr("2027-01-20 18:00"), Tr("2027-01-20 20:00"), Tr("2027-01-10 14:00"), Tr("2027-01-10 18:00"), 240));
        Assert.Equal(0.5m, ReservationRules.GapShortfallHours(Tr("2027-01-20 17:30"), Tr("2027-01-20 20:00"), Tr("2027-01-10 14:00"), Tr("2027-01-10 18:00"), 240));
        Assert.Equal(240m, ReservationRules.GapShortfallHours(Tr("2027-01-10 18:00"), Tr("2027-01-10 19:00"), Tr("2027-01-10 14:00"), Tr("2027-01-10 18:00"), 240));
        Assert.Equal(242m, ReservationRules.GapShortfallHours(Tr("2027-01-10 16:00"), Tr("2027-01-10 19:00"), Tr("2027-01-10 14:00"), Tr("2027-01-10 18:00"), 240)); // 2 saat çakışma
        // ileri yönde: yeni bitiş + 240 saat, mevcut başlangıçtan 1 saat sonra
        Assert.Equal(1m, ReservationRules.GapShortfallHours(Tr("2027-01-20 06:00"), Tr("2027-01-20 09:00"), Tr("2027-01-30 08:00"), Tr("2027-01-30 10:00"), 240));
    }

    [Theory]
    [InlineData(0, 2, false)]
    [InlineData(1, 2, false)] // bu iş ikinci: serbest
    [InlineData(2, 2, true)] // bu iş üçüncü: aşım
    [InlineData(5, 2, true)]
    [InlineData(1, 1, true)]
    public void Open_request_limit_counts_this_request_too(int others, int max, bool exceeds) =>
        Assert.Equal(exceeds, ReservationRules.ExceedsOpenLimit(others, max));

    [Fact]
    public void Settings_validate_the_machine_open_limit()
    {
        Assert.Null(ReservationRules.ValidateSettings(4m, 240, 30, 12, 2));
        Assert.NotNull(ReservationRules.ValidateSettings(4m, 240, 30, 12, 0));
        Assert.NotNull(ReservationRules.ValidateSettings(4m, 240, 30, 12, 51));
    }

    [Fact]
    public void Approval_sms_with_the_longest_names_still_fits_in_300_characters_and_never_cuts_the_time()
    {
        var longName = new string('K', 100); // eski kayıtlarda sınırı aşan ad bile kırpılır
        var worst = ReservationNotificationText.Approved(longName, Tr("2027-01-12 22:00"), Tr("2027-01-13 02:00"), Tr("2027-01-12 10:00"), Tr("2027-01-12 20:00"), longName);
        Assert.True(worst.Sms.Length <= 300, worst.Sms.Length.ToString());
        Assert.Contains("12.01.2027 22:00 - 13.01.2027 02:00", worst.Sms);
        Assert.Contains("12.01.2027 10:00-20:00", worst.Sms);
        Assert.Equal(60, ReservationNotificationText.SmsNameMax);
        var sixty = new string('K', 60);
        var atLimit = ReservationNotificationText.Approved(sixty, Tr("2027-01-12 22:00"), Tr("2027-01-13 02:00"), Tr("2027-01-12 10:00"), Tr("2027-01-12 20:00"), sixty);
        Assert.Contains(sixty, atLimit.Sms);
        Assert.True(atLimit.Sms.Length <= 300);
        foreach (var other in new[]
                 {
                     ReservationNotificationText.Rejected(longName, Tr("2027-01-12 22:00"), Tr("2027-01-13 02:00"), "r").Sms,
                     ReservationNotificationText.CancelledByStaff(longName, Tr("2027-01-12 22:00"), Tr("2027-01-13 02:00"), "r").Sms,
                     ReservationNotificationText.Expired(longName, Tr("2027-01-12 22:00"), Tr("2027-01-13 02:00")).Sms,
                 })
            Assert.True(other.Length <= 300 && other.Contains("13.01.2027 02:00"));
    }
}
