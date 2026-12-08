using ClosedXML.Excel;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Excel;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Import;
using MultiKoop.Api.Modules.Ledger.Services;

namespace MultiKoop.UnitTests;

public class PeriodCalendarTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    [Theory]
    [InlineData(2026, 12, 20, 15, "2026-12-15", "2027-01-14")]
    [InlineData(2026, 12, 15, 15, "2026-12-15", "2027-01-14")]
    [InlineData(2026, 12, 14, 15, "2026-11-15", "2026-12-14")]
    [InlineData(2027, 1, 3, 15, "2026-12-15", "2027-01-14")]
    [InlineData(2026, 12, 20, 1, "2026-12-01", "2026-12-31")]
    [InlineData(2027, 2, 10, 1, "2027-02-01", "2027-02-28")]
    [InlineData(2028, 2, 29, 1, "2028-02-01", "2028-02-29")]
    [InlineData(2027, 3, 1, 28, "2027-02-28", "2027-03-27")]
    public void Containing_finds_the_period_of_a_day(int y, int m, int d, int startDay, string start, string end)
    {
        var (s, e) = PeriodCalendar.Containing(D(y, m, d), startDay);
        Assert.Equal(DateOnly.Parse(start), s);
        Assert.Equal(DateOnly.Parse(end), e);
        Assert.InRange(D(y, m, d), s, e);
    }

    [Fact]
    public void After_continues_from_the_previous_end_and_periods_are_contiguous()
    {
        var (s, e) = PeriodCalendar.Containing(D(2026, 12, 20), 15);
        for (var i = 0; i < 30; i++)
        {
            var (ns, ne) = PeriodCalendar.After(e, 15);
            Assert.Equal(e.AddDays(1), ns);
            Assert.True(ne >= ns);
            Assert.Equal(15, ns.Day);
            (s, e) = (ns, ne);
        }
    }

    [Fact]
    public void Changing_the_start_day_creates_a_short_transition_period_without_touching_existing_ones()
    {
        // Mevcut dönem 15 Ara - 14 Oca (ayar 15 iken oluşmuş). Ayar 1'e çekildi: sonraki dönem 15 Oca'da başlar, 31 Oca'da biter; sonrakisi 1 Şub.
        var existingEnd = D(2027, 1, 14);
        var (s, e) = PeriodCalendar.After(existingEnd, 1);
        Assert.Equal((D(2027, 1, 15), D(2027, 1, 31)), (s, e));
        Assert.Equal((D(2027, 2, 1), D(2027, 2, 28)), PeriodCalendar.After(e, 1));
    }

    [Fact]
    public void Changing_the_start_day_later_creates_a_long_transition_period()
    {
        // Ayar 1 iken biten dönem 31 Oca; ayar 15'e çekildi: 1 Şub - 14 Şub kısa değil, 1 Şub'dan sonraki ilk 15'e kadar (14 Şub) -> kısa.
        Assert.Equal((D(2027, 2, 1), D(2027, 2, 14)), PeriodCalendar.After(D(2027, 1, 31), 15));
        // Önceki dönem 20'sinde bitmişse (ayar 21'di) yeni ayar 15: 21 -> ertesi ayın 14'ü (uzun).
        Assert.Equal((D(2027, 1, 21), D(2027, 2, 14)), PeriodCalendar.After(D(2027, 1, 20), 15));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(29)]
    [InlineData(-1)]
    public void Invalid_start_day_is_rejected(int day)
    {
        Assert.False(PeriodCalendar.IsValidStartDay(day));
        Assert.Throws<ArgumentOutOfRangeException>(() => PeriodCalendar.Containing(D(2026, 1, 1), day));
    }
}

public class TurkeyTimeTests
{
    [Fact]
    public void Day_boundary_uses_turkey_time_not_utc()
    {
        // 31 Ara 21:30 UTC = 1 Oca 00:30 Türkiye (+03:00)
        var instant = new DateTimeOffset(2026, 12, 31, 21, 30, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2027, 1, 1), TurkeyTime.ToLocalDate(instant));
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 21, 0, 0, TimeSpan.Zero), TurkeyTime.StartOfDay(new DateOnly(2027, 1, 1)));
        Assert.Equal(new DateOnly(2026, 12, 31), TurkeyTime.ToLocalDate(new DateTimeOffset(2026, 12, 31, 20, 59, 0, TimeSpan.Zero)));
    }
}

public class MoneyParserTests
{
    [Theory]
    [InlineData("1234", 1234)]
    [InlineData("1.234", 1234)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("1234,5", 1234.5)]
    [InlineData("1234.5", 1234.5)]
    [InlineData("12.345.678,90", 12345678.90)]
    [InlineData(" 250 TL ", 250)]
    [InlineData("₺1.000,00", 1000)]
    [InlineData("-1.500,25", -1500.25)]
    [InlineData("(75,00)", -75)]
    [InlineData("0", 0)]
    public void Parses_turkish_and_invariant_formats(string text, double expected)
    {
        Assert.True(MoneyParser.TryParse(text, out var v));
        Assert.Equal((decimal)expected, v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1,2,3")]
    [InlineData("1.2.3")]
    [InlineData("12,34,56.78")]
    [InlineData("--5")]
    public void Rejects_garbage(string text) => Assert.False(MoneyParser.TryParse(text, out _));
}

public class OpeningBalancePlannerTests
{
    private static readonly Guid H1 = Guid.NewGuid(), H2 = Guid.NewGuid();
    private static readonly IReadOnlyDictionary<string, OpeningHousehold> Households = new Dictionary<string, OpeningHousehold>
    {
        ["U1"] = new(H1, "Bir", true), ["U2"] = new(H2, "İki", false),
    };
    private static OpeningBalanceRowInput R(int n, string member, decimal? amount, string? err = null, bool formula = false) => new(n, member, amount, err, formula);
    private static IReadOnlyList<OpeningPlanRow> Plan(OpeningBalanceRowInput[] rows, Dictionary<Guid, OpeningExisting>? existing = null) =>
        OpeningBalancePlanner.Plan(rows, Households, existing ?? []);

    [Fact]
    public void Positive_is_debit_negative_is_credit_zero_and_blank_are_skipped()
    {
        var plan = Plan([R(2, "U1", 1500.50m), R(3, "U2", -200m), R(4, "U1x", 0m)]);
        Assert.Equal((OpeningAction.Add, LedgerDirection.Debit, 1500.50m), (plan[0].Action, plan[0].Direction!.Value, plan[0].AbsAmount));
        Assert.Equal((OpeningAction.Add, LedgerDirection.Credit, 200m), (plan[1].Action, plan[1].Direction!.Value, plan[1].AbsAmount));
        Assert.Contains("pasif", plan[1].Warnings.Single(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(OpeningAction.Error, plan[2].Action); // bilinmeyen üye no
        var blank = Plan([R(2, "U1", null), R(3, "U2", 0m)]);
        Assert.All(blank, p => Assert.Equal(OpeningAction.Skip, p.Action));
    }

    [Fact]
    public void Unknown_member_duplicate_member_bad_amount_and_formula_are_errors()
    {
        Assert.Equal(OpeningAction.Error, Plan([R(2, "", 5m)])[0].Action);
        var dup = Plan([R(2, "U1", 5m), R(3, "U1", 6m)]);
        Assert.All(dup, p => Assert.Equal(OpeningAction.Error, p.Action));
        Assert.Equal(OpeningAction.Error, Plan([R(2, "U1", 5.123m)])[0].Action);
        Assert.Equal(OpeningAction.Error, Plan([R(2, "U1", 1_000_000_000m)])[0].Action);
        Assert.Equal(OpeningAction.Error, Plan([R(2, "U1", null, "Tutar okunamadı")])[0].Action);
        Assert.Equal(OpeningAction.Error, Plan([R(2, "U1", 5m, formula: true)])[0].Action);
    }

    [Fact]
    public void Second_import_for_the_same_household_is_blocked_unless_the_earlier_one_was_reversed()
    {
        var blocked = Plan([R(2, "U1", 100m)], new() { [H1] = new OpeningExisting(true, 1) });
        Assert.Equal(OpeningAction.Error, blocked[0].Action);
        Assert.Equal(OpeningBalancePlanner.AlreadyImported, blocked[0].Errors.Single());

        var reImport = Plan([R(2, "U1", 100m)], new() { [H1] = new OpeningExisting(false, 3) });
        Assert.Equal(OpeningAction.Add, reImport[0].Action);
        Assert.Equal(3, reImport[0].Revision);
    }

    [Fact]
    public void Zero_amount_row_for_an_already_imported_household_is_just_skipped()
    {
        Assert.Equal(OpeningAction.Skip, Plan([R(2, "U1", 0m)], new() { [H1] = new OpeningExisting(true, 1) })[0].Action);
    }
}

public class OpeningBalanceReaderTests
{
    private static byte[] Workbook(Action<IXLWorksheet> fill)
    {
        using var wb = new XLWorkbook();
        fill(wb.AddWorksheet("Ciftci_Uye_Listesi"));
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    [Fact]
    public void Reads_member_no_and_carry_debt_columns_number_and_text_formats()
    {
        var bytes = Workbook(ws =>
        {
            ws.Cell(1, 1).Value = "Üye Kodu"; ws.Cell(1, 2).Value = "Adı Soyadı"; ws.Cell(1, 3).Value = "Önceki Dönem Devir Borcu";
            ws.Cell(2, 1).Value = "u-1"; ws.Cell(2, 2).Value = "x"; ws.Cell(2, 3).Value = 1234.56;
            ws.Cell(3, 1).Value = "U2"; ws.Cell(3, 3).Value = "1.000,50";
            ws.Cell(4, 1).Value = "U3"; ws.Cell(4, 3).Value = "abc";
            ws.Cell(5, 1).Value = "U4";
            ws.Cell(6, 1).Value = "U5"; ws.Cell(6, 3).FormulaA1 = "=1+1";
        });
        var rows = OpeningBalanceReader.Read("a.xlsx", bytes, new ExcelLimits());
        Assert.Equal(5, rows.Count);
        Assert.Equal(("U-1", 1234.56m), (rows[0].MemberNo, rows[0].Amount!.Value));
        Assert.Equal(1000.50m, rows[1].Amount);
        Assert.NotNull(rows[2].ParseError);
        Assert.Null(rows[3].Amount);
        Assert.True(rows[4].HasFormula);
    }

    [Fact]
    public void Missing_amount_column_is_a_clear_error_and_non_xlsx_is_rejected()
    {
        var bytes = Workbook(ws => { ws.Cell(1, 1).Value = "Üye Kodu"; ws.Cell(1, 2).Value = "Telefon"; });
        Assert.Throws<MultiKoop.Api.Common.Errors.ApiException>(() => OpeningBalanceReader.Read("a.xlsx", bytes, new ExcelLimits()));
        Assert.Throws<MultiKoop.Api.Common.Errors.ApiException>(() => OpeningBalanceReader.Read("a.csv", [1, 2, 3], new ExcelLimits()));
    }
}

public class LedgerRequestRulesTests
{
    private static LedgerAppendRequest Req(
        LedgerCategory cat = LedgerCategory.ModuleCharge, LedgerDirection dir = LedgerDirection.Debit, decimal amount = 100m,
        string source = LedgerSources.Feed, LedgerUnit? unit = null, decimal? qty = null, decimal? price = null) =>
        new(Guid.NewGuid(), dir, cat, amount, source, Guid.NewGuid(), 0, unit, qty, price);

    private static void Rejected(LedgerAppendRequest r) => Assert.Throws<MultiKoop.Api.Common.Errors.ApiException>(() => LedgerRequestRules.Validate(r));

    [Theory]
    [InlineData("1.2345", "10")]         // miktar en fazla 3 ondalık
    [InlineData("1", "10.12345")]        // birim fiyat en fazla 4 ondalık
    [InlineData("2000000000", "1")]      // miktar üst sınırı
    [InlineData("1", "2000000")]         // birim fiyat üst sınırı
    public void Quantity_and_unit_price_scale_and_bounds_are_enforced(string qty, string price)
    {
        var q = decimal.Parse(qty, System.Globalization.CultureInfo.InvariantCulture);
        var p = decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture);
        Rejected(Req(unit: LedgerUnit.Bag, qty: q, price: p));
    }

    [Fact]
    public void Allowed_scales_pass_and_amount_has_an_upper_bound()
    {
        Assert.Null(Record.Exception(() => LedgerRequestRules.Validate(Req(amount: Money.LineAmount(123.456m, 18.5001m), unit: LedgerUnit.Kg, qty: 123.456m, price: 18.5001m))));
        Rejected(Req(LedgerCategory.OpeningBalance, LedgerDirection.Credit, LedgerRequestRules.MaxAmount + 1, LedgerSources.OpeningBalance));
        Assert.Null(Record.Exception(() => LedgerRequestRules.Validate(Req(LedgerCategory.OpeningBalance, LedgerDirection.Credit, LedgerRequestRules.MaxAmount, LedgerSources.OpeningBalance))));
    }

    [Fact]
    public void Import_file_hash_is_stable_lowercase_hex_and_mismatch_is_a_conflict()
    {
        var bytes = new byte[] { 1, 2, 3 };
        var h = ImportFileHash.Compute(bytes);
        Assert.Equal(64, h.Length);
        Assert.Equal(h.ToLowerInvariant(), h);
        ImportFileHash.EnsureMatches(h.ToUpperInvariant(), bytes);
        Assert.Equal(409, Assert.Throws<MultiKoop.Api.Common.Errors.ApiException>(() => ImportFileHash.EnsureMatches(h, [1, 2, 4])).StatusCode);
        Assert.Throws<MultiKoop.Api.Common.Errors.RequestValidationException>(() => ImportFileHash.EnsureMatches(null, bytes));
    }

    [Theory]
    [InlineData("MKP01", 409, "period_closed")]
    [InlineData("MKP02", 409, "conflict")]
    [InlineData("MKP03", 400, "bad_request")]
    [InlineData("MKP04", 409, "ledger_immutable")]
    [InlineData("MKP05", 409, "settlement_locked")]
    [InlineData("MKP06", 409, "price_history_immutable")]
    [InlineData("MKP07", 409, "period_immutable")]
    public void Trigger_error_codes_map_to_http_errors(string sqlState, int status, string code)
    {
        var pg = new Npgsql.PostgresException("x", "ERROR", "ERROR", sqlState);
        var ex = new Microsoft.EntityFrameworkCore.DbUpdateException("t", pg);
        var mapped = MultiKoop.Api.Common.Errors.DatabaseErrors.ToConflict(ex);
        Assert.NotNull(mapped);
        Assert.Equal((status, code), (mapped!.StatusCode, mapped.Code));
        Assert.True(MultiKoop.Api.Common.Errors.DatabaseErrors.IsExpected(ex));
    }

    [Fact]
    public void Valid_requests_pass() =>
        Assert.Null(Record.Exception(() => LedgerRequestRules.Validate(Req(unit: LedgerUnit.Bag, qty: 2m, price: 50m))));

    [Theory]
    [InlineData("Vet")]
    [InlineData("Veterinary")]
    [InlineData("")]
    [InlineData("Unknown")]
    public void Veterinary_and_unknown_sources_never_reach_the_ledger(string source) => Rejected(Req(source: source));

    [Fact]
    public void Amount_must_be_positive_cents() { Rejected(Req(amount: 0m)); Rejected(Req(amount: -5m)); Rejected(Req(amount: 1.005m)); }

    [Fact]
    public void Quantity_price_unit_come_together_and_amount_matches_rounded_product()
    {
        Rejected(Req(unit: LedgerUnit.Kg, qty: 10m));
        Rejected(Req(unit: LedgerUnit.Kg, qty: 10m, price: 18.5m, amount: 184m));
        Rejected(Req(unit: LedgerUnit.Kg, qty: 0m, price: 18.5m, amount: 0.01m));
        Assert.Null(Record.Exception(() => LedgerRequestRules.Validate(Req(LedgerCategory.MilkEarning, LedgerDirection.Credit, 185m, LedgerSources.Milk, LedgerUnit.Kg, 10m, 18.5m))));
    }

    [Fact]
    public void Natural_directions_are_enforced_for_milk_charge_and_payout()
    {
        Rejected(Req(LedgerCategory.MilkEarning, LedgerDirection.Debit));
        Rejected(Req(LedgerCategory.ModuleCharge, LedgerDirection.Credit));
        Rejected(Req(LedgerCategory.Payout, LedgerDirection.Credit));
        Assert.Null(Record.Exception(() => LedgerRequestRules.Validate(Req(LedgerCategory.OpeningBalance, LedgerDirection.Credit, source: LedgerSources.OpeningBalance))));
    }

    [Fact]
    public void ForQuantity_computes_the_amount_with_the_single_rounding_rule()
    {
        var r = LedgerAppendRequest.ForQuantity(Guid.NewGuid(), LedgerDirection.Credit, LedgerCategory.MilkEarning, LedgerUnit.Kg, 123.456m, 18.5m, LedgerSources.Milk, Guid.NewGuid());
        Assert.Equal(Money.LineAmount(123.456m, 18.5m), r.Amount);
        Assert.Null(Record.Exception(() => LedgerRequestRules.Validate(r)));
    }

    [Fact]
    public void Ledger_sources_do_not_contain_veterinary() =>
        Assert.DoesNotContain(LedgerSources.All, s => s.Contains("vet", StringComparison.OrdinalIgnoreCase));
}
