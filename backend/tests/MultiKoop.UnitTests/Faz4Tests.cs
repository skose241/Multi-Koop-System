using System.Reflection;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Modules.Access.Features;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Veterinary;
using MultiKoop.Api.Modules.Veterinary.Domain;

namespace MultiKoop.UnitTests;

public class VetEarTagTests
{
    [Theory]
    [InlineData("tr 12 34 56", "TR123456")]
    [InlineData("  tr-123456 ", "TR-123456")]
    [InlineData("TR\t123", "TR123")]
    public void Normalize_removes_spaces_and_uppercases(string input, string expected) => Assert.Equal(expected, EarTag.Normalize(input));

    [Theory]
    [InlineData("TR1234", true)]
    [InlineData("TR12", true)]
    [InlineData("TR1", false)]
    [InlineData("TR 12", false)]            // normalize edilmemiş değer geçerli sayılmaz
    [InlineData("TR12345678901234567890", false)]
    [InlineData("TR12!", false)]
    public void Validity(string normalized, bool valid) => Assert.Equal(valid, EarTag.IsValid(normalized));
}

public class VetCalculatorTests
{
    [Fact]
    public void Line_amount_rounds_per_line_away_from_zero_at_cent_precision()
    {
        Assert.Equal(50.00m, VetCalculator.LineAmount(1.5m, 33.33m));   // 49,995 -> 50,00
        Assert.Equal(0.01m, VetCalculator.LineAmount(0.001m, 5m));      // 0,005 -> 0,01
        Assert.Equal(12.35m, VetCalculator.LineAmount(1m, 12.345m));    // 4 ondalıklı birim fiyat
    }

    [Fact]
    public void Totals_split_service_and_medicine_and_sum_rounded_lines()
    {
        var a = VetCalculator.LineAmount(1m, 350m);
        var b = VetCalculator.LineAmount(2.5m, 33.33m);    // 83,325 -> 83,33
        var c = VetCalculator.LineAmount(3m, 85m);
        var (service, medicine, total) = VetCalculator.Totals([(VetItemKind.Service, a), (VetItemKind.Medicine, b), (VetItemKind.Medicine, c)]);
        Assert.Equal(350m, service);
        Assert.Equal(83.33m + 255m, medicine);
        Assert.Equal(688.33m, total);
    }

    [Theory]
    [InlineData(100, 0, VetPaymentStatus.Unpaid)]
    [InlineData(100, 0.01, VetPaymentStatus.Partial)]
    [InlineData(100, 99.99, VetPaymentStatus.Partial)]
    [InlineData(100, 100, VetPaymentStatus.Paid)]
    [InlineData(0, 0, VetPaymentStatus.Paid)]
    public void Payment_status_is_derived_from_paid_amount(double total, double paid, VetPaymentStatus expected) =>
        Assert.Equal(expected, VetCalculator.PaymentStatus((decimal)total, (decimal)paid));

    [Fact]
    public void Decimal_places_check() { Assert.True(VetCalculator.HasAtMostDecimals(1.123m, 3)); Assert.False(VetCalculator.HasAtMostDecimals(1.1234m, 3)); }
}

public class VetPaymentAllocatorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static OpenVetRecord R(int id, int dayOffset, decimal outstanding) => new(new Guid(id, 0, 0, new byte[8]), T0.AddDays(dayOffset), outstanding);

    [Fact]
    public void Auto_allocates_to_oldest_unpaid_first_regardless_of_input_order()
    {
        var newest = R(3, 5, 100m); var oldest = R(1, 0, 200m); var middle = R(2, 2, 300m);
        var r = VetPaymentAllocator.Auto([newest, oldest, middle], 450m);
        Assert.True(r.IsOk);
        Assert.Equal([(oldest.RecordId, 200m), (middle.RecordId, 250m)], r.Allocations.Select(a => (a.RecordId, a.Amount)));
        Assert.Equal(450m, r.Allocations.Sum(a => a.Amount));
    }

    [Fact]
    public void Auto_pays_exact_balance_and_rejects_overpayment()
    {
        var open = new[] { R(1, 0, 100m), R(2, 1, 50.50m) };
        Assert.True(VetPaymentAllocator.Auto(open, 150.50m).IsOk);
        Assert.Equal(VetAllocationError.ExceedsBalance, VetPaymentAllocator.Auto(open, 150.51m).Error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Auto_rejects_non_positive_amount(double amount) => Assert.Equal(VetAllocationError.Invalid, VetPaymentAllocator.Auto([R(1, 0, 100m)], (decimal)amount).Error);

    [Fact]
    public void Auto_rejects_sub_cent_amount() => Assert.Equal(VetAllocationError.Invalid, VetPaymentAllocator.Auto([R(1, 0, 100m)], 10.005m).Error);

    [Fact]
    public void Explicit_requires_sum_to_equal_amount_and_each_part_within_outstanding()
    {
        var a = R(1, 0, 100m); var b = R(2, 1, 100m);
        Assert.True(VetPaymentAllocator.Explicit([a, b], [new(b.RecordId, 60m), new(a.RecordId, 40m)], 100m).IsOk);
        Assert.Equal(VetAllocationError.SumMismatch, VetPaymentAllocator.Explicit([a, b], [new(a.RecordId, 40m)], 100m).Error);
        Assert.Equal(VetAllocationError.ExceedsRecordOutstanding, VetPaymentAllocator.Explicit([a, b], [new(a.RecordId, 100.01m)], 100.01m).Error);
        Assert.Equal(VetAllocationError.UnknownRecord, VetPaymentAllocator.Explicit([a], [new(b.RecordId, 10m)], 10m).Error);
        Assert.Equal(VetAllocationError.Invalid, VetPaymentAllocator.Explicit([a], [new(a.RecordId, 10m), new(a.RecordId, 10m)], 20m).Error);
        Assert.Equal(VetAllocationError.Invalid, VetPaymentAllocator.Explicit([a], [new(a.RecordId, 0m)], 10m).Error);
    }
}

public class VetReminderScheduleTests
{
    [Fact]
    public void Send_time_is_the_day_before_at_eight_turkey_time()
    {
        var sendAt = VetReminderSchedule.SendAt(new DateOnly(2026, 12, 20));
        Assert.Equal(new DateOnly(2026, 12, 19), TurkeyTime.ToLocalDate(sendAt));
        Assert.Equal(TurkeyTime.StartOfDay(new DateOnly(2026, 12, 19)).AddHours(8), sendAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 19, 5, 0, 0, TimeSpan.Zero), sendAt); // 08:00 +03:00 = 05:00 UTC
    }

    [Fact]
    public void Decision_waits_before_send_time_sends_after_and_expires_after_the_check_day()
    {
        var check = new DateOnly(2026, 12, 20);
        var sendAt = VetReminderSchedule.SendAt(check);
        Assert.Equal(VetReminderSchedule.Decision.Wait, VetReminderSchedule.Decide(check, sendAt, null, null, sendAt.AddMinutes(-1)));
        Assert.Equal(VetReminderSchedule.Decision.Send, VetReminderSchedule.Decide(check, sendAt, null, null, sendAt));
        Assert.Equal(VetReminderSchedule.Decision.Send, VetReminderSchedule.Decide(check, sendAt, null, null, TurkeyTime.StartOfDay(check).AddHours(9)));
        Assert.Equal(VetReminderSchedule.Decision.Expired, VetReminderSchedule.Decide(check, sendAt, null, null, TurkeyTime.StartOfDay(check.AddDays(1)).AddHours(1)));
    }

    [Fact]
    public void Already_sent_or_cancelled_is_never_sent_again()
    {
        var check = new DateOnly(2026, 12, 20);
        var sendAt = VetReminderSchedule.SendAt(check);
        var later = sendAt.AddHours(1);
        Assert.Equal(VetReminderSchedule.Decision.Wait, VetReminderSchedule.Decide(check, sendAt, later, null, later));
        Assert.Equal(VetReminderSchedule.Decision.Wait, VetReminderSchedule.Decide(check, sendAt, null, later, later));
    }

    [Fact]
    public void Only_future_days_are_scheduled()
    {
        var now = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        Assert.True(VetReminderSchedule.ShouldSchedule(new DateOnly(2026, 12, 11), now));
        Assert.False(VetReminderSchedule.ShouldSchedule(new DateOnly(2026, 12, 10), now));
        Assert.False(VetReminderSchedule.ShouldSchedule(new DateOnly(2026, 12, 9), now));
    }

    [Fact]
    public void Body_is_generic_with_no_ear_tag_or_personal_data()
    {
        var day = new DateOnly(2026, 12, 20);
        Assert.Equal("Yarın veteriner kontrolünüz var.", VetReminderSchedule.Body(VetCheckKind.Checkup, day, day.AddDays(-1)));
        Assert.Equal("Yarın veteriner doz zamanınız var.", VetReminderSchedule.Body(VetCheckKind.NextDose, day, day.AddDays(-1)));
        Assert.Equal("Yarın veteriner aşınız var.", VetReminderSchedule.Body(VetCheckKind.Vaccination, day, day.AddDays(-1)));
        Assert.Equal("Bugün veteriner ziyaretiniz var.", VetReminderSchedule.Body(VetCheckKind.Other, day, day));
    }

    [Fact]
    public void Backoff_grows_with_attempts_and_is_capped()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), VetReminderSchedule.Backoff(1));
        Assert.Equal(TimeSpan.FromMinutes(15), VetReminderSchedule.Backoff(2));
        Assert.Equal(TimeSpan.FromHours(1), VetReminderSchedule.Backoff(3));
        Assert.Equal(TimeSpan.FromHours(3), VetReminderSchedule.Backoff(4));
        Assert.Equal(TimeSpan.FromHours(3), VetReminderSchedule.Backoff(99));
        // 5. başarısızlıkta iptal: toplam bekleme 5+15+60+180 dk = 4 sa 20 dk
        Assert.Equal(TimeSpan.FromMinutes(260), Enumerable.Range(1, 4).Aggregate(TimeSpan.Zero, (t, i) => t + VetReminderSchedule.Backoff(i)));
        Assert.Equal(5, VetReminderSchedule.MaxAttempts);
    }
}

public class VetPrivacyAndIsolationTests
{
    private static IEnumerable<Type> VetTypes() => typeof(VeterinaryModule).Assembly.GetTypes()
        .Where(t => t.Namespace?.StartsWith("MultiKoop.Api.Modules.Veterinary", StringComparison.Ordinal) == true);

    [Fact]
    public void Every_vet_command_is_hidden_from_audit_views_and_labelled()
    {
        var commands = VetTypes().Where(t => !t.IsAbstract && t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>))).Select(t => t.Name).ToList();
        Assert.True(commands.Count >= 14);
        Assert.All(commands, c => Assert.Contains(c, AuditPrivacy.HiddenOperations));
        Assert.All(commands, c => Assert.True(AuditOperationLabels.All.ContainsKey(c), c));
        Assert.Contains(SystemAuditOperations.DemoVetSeed, AuditPrivacy.HiddenOperations);
        // Teknik (sistem sahibi) kayıtlarıyla kesişmez.
        Assert.Empty(AuditPrivacy.HiddenOperations.Intersect(TechnicalOperations.Names));
    }

    [Fact]
    public void Vet_module_never_touches_the_ledger()
    {
        // Tür düzeyi: hiçbir veteriner tipi (alan, kurucu parametresi, özellik) Ledger ad alanından bir tipe bağlı değildir.
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var offenders = new List<string>();
        foreach (var t in VetTypes())
        {
            var used = t.GetConstructors(all).SelectMany(c => c.GetParameters().Select(p => p.ParameterType))
                .Concat(t.GetFields(all).Select(f => f.FieldType)).Concat(t.GetProperties(all).Select(p => p.PropertyType));
            offenders.AddRange(used.Where(u => (u.Namespace ?? "").Contains("Modules.Ledger", StringComparison.Ordinal) || (u.Namespace ?? "").Contains("Modules.Settlement", StringComparison.Ordinal))
                .Select(u => $"{t.Name} -> {u.Name}"));
        }
        Assert.Empty(offenders);

        // Kaynak düzeyi: veteriner kaynak dosyaları ILedger/LedgerEntries/Settlement'a hiç değinmez.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "MultiKoop.Api"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var vetDir = Path.Combine(dir.FullName, "src", "MultiKoop.Api", "Modules", "Veterinary");
        foreach (var file in Directory.EnumerateFiles(vetDir, "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("ILedger", text);
            Assert.DoesNotContain("LedgerEntries", text);
            Assert.DoesNotContain("Modules.Ledger", text);
            Assert.DoesNotContain("Modules.Settlement", text);
        }
    }

    [Fact]
    public void Ledger_sources_do_not_include_veterinary() =>
        Assert.DoesNotContain(MultiKoop.Api.Modules.Ledger.Domain.LedgerSources.All, s => s.Contains("vet", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Only_the_veterinarian_role_holds_vet_permissions_and_they_are_financial_except_animals()
    {
        var vetCodes = PermissionCatalog.Definitions.Where(d => d.Code.StartsWith("Vet.", StringComparison.Ordinal)).ToList();
        Assert.True(vetCodes.Count >= 9);
        Assert.All(vetCodes.Where(d => !d.Code.StartsWith("Vet.Animals", StringComparison.Ordinal)), d => Assert.True(d.IsFinancial, d.Code));
        foreach (var role in RoleSeed.Roles.Where(r => r.Key != "veterinarian"))
            Assert.DoesNotContain(role.Permissions, p => p.StartsWith("Vet.", StringComparison.Ordinal)); // YK, muhasebe, SS, diğer personel veteriner iznine sahip değildir
        var vet = RoleSeed.Roles.Single(r => r.Key == "veterinarian").Permissions;
        Assert.All(vetCodes.Where(d => d.Scope == PermissionScope.All), d => Assert.Contains(d.Code, vet));
        Assert.All(vetCodes.Where(d => d.Scope == PermissionScope.Own), d => Assert.True(d.ForHouseholdResponsible));
    }
}

public class VetAuditPrivacyTests
{
    [Theory]
    [InlineData(typeof(Animal), nameof(Animal.Name))]
    [InlineData(typeof(AnimalOwnership), nameof(AnimalOwnership.Note))]
    [InlineData(typeof(VetPriceItem), nameof(VetPriceItem.Name))]
    [InlineData(typeof(VetRecord), nameof(VetRecord.Description))]
    [InlineData(typeof(VetRecord), nameof(VetRecord.InternalNote))]
    [InlineData(typeof(VetRecord), nameof(VetRecord.CancelReason))]
    [InlineData(typeof(VetRecordLine), nameof(VetRecordLine.Name))]
    [InlineData(typeof(VetRecordRevision), nameof(VetRecordRevision.OldSnapshot))]
    [InlineData(typeof(VetRecordRevision), nameof(VetRecordRevision.NewSnapshot))]
    [InlineData(typeof(VetRecordRevision), nameof(VetRecordRevision.Reason))]
    [InlineData(typeof(VetPayment), nameof(VetPayment.Note))]
    [InlineData(typeof(VetPayment), nameof(VetPayment.CancelReason))]
    [InlineData(typeof(VetAnimalNote), nameof(VetAnimalNote.Notes))]
    public void Free_text_properties_are_audit_ignored(Type entity, string property) =>
        Assert.NotNull(entity.GetProperty(property)!.GetCustomAttribute<MultiKoop.Api.Common.Security.AuditIgnoreAttribute>());

    [Fact]
    public void Animal_has_no_shared_notes_column() => Assert.Null(typeof(Animal).GetProperty("Notes"));
}
