using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Excel;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Households.Import;

namespace MultiKoop.UnitTests;

/// <summary>Test Excel'leri testte üretilir; gerçek veri kullanılmaz. Yapı: çok sayfalı çalışma kitabı, başlık 4. satırda.</summary>
internal static class SampleWorkbook
{
    public static readonly string[] Headers =
        ["Üye Kodu", "TC Kimlik No", "Adı Soyadı", "Cep Telefonu", "Mahalle / Mevki", "Hesap Durumu", "Önceki Dönem Devir Borcu (₺)"];

    public static string Tc(int i) => NationalId.Complete($"5{i:00000000}");
    public static string Phone(int i) => $"0555{i:0000000}";

    /// <summary>Örnek dosyanın yapısı: önce başka sayfalar, üye sayfası "Ciftci_Uye_Listesi"; 1. satır başlık metni (birleşik), 2. açıklama, 3. boş, 4. sütun başlıkları.</summary>
    public static byte[] Build(IEnumerable<object?[]>? dataRows = null, int members = 3, string sheetName = "Ciftci_Uye_Listesi",
        int headerRow = 4, string[]? headers = null, bool otherSheets = true)
    {
        using var wb = new XLWorkbook();
        if (otherSheets)
        {
            var other = wb.AddWorksheet("Gunluk_Sut_Kayitlari");
            other.Cell(1, 1).Value = "Tarih"; other.Cell(1, 2).Value = "Litre"; other.Cell(2, 1).Value = "x"; other.Cell(2, 2).Value = 12;
        }
        var ws = wb.AddWorksheet(sheetName);
        if (headerRow >= 3)
        {
            ws.Cell(1, 1).Value = "ÇİFTÇİ ÜYE LİSTESİ";
            ws.Range(1, 1, 1, 7).Merge();
            ws.Cell(2, 1).Value = "Açıklama satırı";
        }
        var h = headers ?? Headers;
        for (var c = 0; c < h.Length; c++) ws.Cell(headerRow, c + 1).Value = h[c];
        var rows = dataRows ?? Enumerable.Range(1, members).Select(i => new object?[]
            { $"CFT-{i:000}", Tc(i), $"Üye {i}", Phone(i), "Mevki", "OTP Bekliyor", 1250.50m * i });
        var r = headerRow + 1;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                switch (row[c])
                {
                    case null: break;
                    case long l: ws.Cell(r, c + 1).Value = l; break;
                    case decimal d: ws.Cell(r, c + 1).Value = d; break;
                    case double d: ws.Cell(r, c + 1).Value = d; break;
                    case string s when s.StartsWith('='): ws.Cell(r, c + 1).FormulaA1 = s[1..]; break;
                    default: ws.Cell(r, c + 1).Value = row[c]!.ToString(); break;
                }
            }
            r++;
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}

public class WorkbookSheetsTests
{
    [Theory]
    [InlineData("Üye Kodu", "uyekodu")]
    [InlineData("  ÜYE_KODU ", "uyekodu")]
    [InlineData("TC Kimlik No", "tckimlikno")]
    [InlineData("Adı Soyadı", "adisoyadi")]
    [InlineData("ADI SOYADI", "adisoyadi")]
    [InlineData("Önceki Dönem Devir Borcu (₺)", "oncekidonemdevirborcu")]
    [InlineData("I İ ı i", "iiii")]
    [InlineData(null, "")]
    public void Normalize_is_turkish_case_space_and_punctuation_insensitive(string? input, string expected) =>
        Assert.Equal(expected, WorkbookSheets.Normalize(input));
}

public class MemberWorkbookReaderTests
{
    private static readonly ExcelLimits Limits = new();

    [Fact]
    public void Reads_sample_structure_with_header_on_row_4_in_named_sheet_and_ignores_extra_columns()
    {
        var rows = MemberWorkbookReader.Read("uyeler.xlsx", SampleWorkbook.Build(members: 15), Limits);
        Assert.Equal(15, rows.Count);
        Assert.Equal(5, rows[0].RowNumber);
        Assert.Equal("CFT-001", rows[0].MemberNo);
        Assert.Equal(SampleWorkbook.Tc(1), rows[0].NationalId);
        Assert.Equal("Üye 1", rows[0].FullName);
        Assert.Equal("0555" + "0000001", rows[0].Phone);
    }

    [Fact]
    public void Numeric_cells_are_read_as_whole_numbers_without_scientific_notation_and_phone_normalizes_even_if_zero_is_lost()
    {
        var rows = MemberWorkbookReader.Read("u.xlsx", SampleWorkbook.Build(
            [new object?[] { "CFT-001", long.Parse(SampleWorkbook.Tc(1)), "Ali", 5551234567L }]), Limits);
        Assert.Equal(SampleWorkbook.Tc(1), rows[0].NationalId);
        Assert.Equal("5551234567", rows[0].Phone);
        Assert.True(PhoneNumber.TryNormalize(rows[0].Phone, out var p));
        Assert.Equal("+905551234567", p);
    }

    [Fact]
    public void Header_row_position_and_order_do_not_matter_and_headers_are_tolerant()
    {
        string[] headers = ["adı soyadı", "CEP TELEFONU", "tc kimlik no", "ÜYE KODU"];
        var bytes = SampleWorkbook.Build([new object?[] { "Ayşe", "5551234567", SampleWorkbook.Tc(2), "cft-9" }], headerRow: 1, headers: headers);
        var rows = MemberWorkbookReader.Read("u.xlsx", bytes, Limits);
        var row = Assert.Single(rows);
        Assert.Equal("CFT-9", row.MemberNo);
        Assert.Equal("Ayşe", row.FullName);
    }

    [Fact]
    public void Falls_back_to_other_sheet_with_expected_headers_when_named_sheet_missing()
    {
        var bytes = SampleWorkbook.Build(sheetName: "Uyeler", members: 2);
        Assert.Equal(2, MemberWorkbookReader.Read("u.xlsx", bytes, Limits).Count);
    }

    [Fact]
    public void Missing_required_column_gives_clear_error_naming_it()
    {
        string[] headers = ["Üye Kodu", "TC Kimlik No", "Adı Soyadı"];
        var ex = Assert.Throws<ApiException>(() => MemberWorkbookReader.Read("u.xlsx", SampleWorkbook.Build(headers: headers, dataRows: []), Limits));
        Assert.Contains("Cep Telefonu", ex.Message);
    }

    [Fact]
    public void No_member_sheet_gives_clear_error()
    {
        using var wb = new XLWorkbook();
        wb.AddWorksheet("Baska").Cell(1, 1).Value = "bir şey";
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        var ex = Assert.Throws<ApiException>(() => MemberWorkbookReader.Read("u.xlsx", ms.ToArray(), Limits));
        Assert.Contains("bulunamadı", ex.Message);
    }

    [Fact]
    public void Blank_rows_are_skipped_and_formula_cells_are_flagged_not_evaluated()
    {
        var bytes = SampleWorkbook.Build([
            new object?[] { "CFT-001", SampleWorkbook.Tc(1), "Ali", "5551234567" },
            new object?[] { null, null, null, null },
            new object?[] { "CFT-002", SampleWorkbook.Tc(2), "=1+1", "5551234568" },
        ]);
        var rows = MemberWorkbookReader.Read("u.xlsx", bytes, Limits);
        Assert.Equal(2, rows.Count);
        Assert.False(rows[0].HasFormula);
        Assert.True(rows[1].HasFormula);
    }
}

public class SafeXlsxTests
{
    private static byte[] ZipWith(Action<ZipArchive> fill, bool valid = true)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            if (valid)
            {
                Write(zip, "[Content_Types].xml", "<Types/>");
                Write(zip, "xl/workbook.xml", "<workbook/>");
            }
            fill(zip);
        }
        return ms.ToArray();
    }

    private static void Write(ZipArchive zip, string name, string content)
    {
        using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.SmallestSize).Open(), new UTF8Encoding(false));
        w.Write(content);
    }

    private static ApiException Rejects(string name, byte[] bytes, ExcelLimits? limits = null) =>
        Assert.Throws<ApiException>(() => SafeXlsx.Validate(name, bytes, limits ?? new ExcelLimits()));

    [Fact]
    public void Rejects_wrong_extension_even_for_valid_content() =>
        Assert.Contains(".xlsx", Rejects("uyeler.xls", SampleWorkbook.Build()).Message);

    [Theory]
    [InlineData("uyeler.csv")]
    [InlineData("uyeler.xlsm")]
    [InlineData("uyeler.xlsx.exe")]
    public void Rejects_other_extensions(string name) => Rejects(name, SampleWorkbook.Build());

    [Fact]
    public void Rejects_empty_and_non_zip_content()
    {
        Rejects("a.xlsx", []);
        Rejects("a.xlsx", Encoding.UTF8.GetBytes("Üye,TC\nCFT-1,123"));
        Rejects("a.xlsx", [(byte)'P', (byte)'K', 3, 4, 1, 2, 3]); // başlık var ama zip değil
    }

    [Fact]
    public void Rejects_oversized_file() =>
        Rejects("a.xlsx", SampleWorkbook.Build(members: 50), new ExcelLimits { MaxFileBytes = 1000 });

    [Fact]
    public void Rejects_zip_bomb_by_actual_uncompressed_size_even_if_file_is_tiny()
    {
        var bomb = ZipWith(zip => Write(zip, "xl/media/big.bin", new string('A', 5_000_000)));
        Assert.True(bomb.Length < 20_000);
        var ex = Rejects("a.xlsx", bomb, new ExcelLimits { MaxUncompressedBytes = 1_000_000 });
        Assert.Contains("boyut", ex.Message);
    }

    [Fact]
    public void Rejects_too_many_rows_in_a_sheet_before_clearxml_loads_it()
    {
        var bytes = SampleWorkbook.Build(members: 300);
        var ex = Rejects("a.xlsx", bytes, new ExcelLimits { MaxRows = 100 });
        Assert.Contains("satır", ex.Message);
    }

    [Fact]
    public void Rejects_too_many_entries_and_missing_workbook_parts_and_macros()
    {
        Rejects("a.xlsx", ZipWith(z => { for (var i = 0; i < 30; i++) Write(z, $"x/{i}.xml", "<a/>"); }), new ExcelLimits { MaxEntries = 10 });
        Rejects("a.xlsx", ZipWith(z => Write(z, "foo.txt", "x"), valid: false));
        Rejects("a.xlsx", ZipWith(z => Write(z, "xl/vbaProject.bin", "x")));
    }

    [Fact]
    public void Does_not_process_dtd_in_worksheet_xml()
    {
        var xml = "<?xml version=\"1.0\"?><!DOCTYPE d [<!ENTITY x SYSTEM \"file:///c:/windows/win.ini\">]><worksheet><sheetData><row>&x;</row></sheetData></worksheet>";
        var ex = Rejects("a.xlsx", ZipWith(z => Write(z, "xl/worksheets/sheet1.xml", xml)));
        Assert.Contains("bozuk", ex.Message);
    }

    [Fact]
    public void Valid_generated_workbook_passes() => SafeXlsx.Validate("ok.xlsx", SampleWorkbook.Build(members: 15), new ExcelLimits());

    [Fact]
    public void Corrupt_zip_with_valid_header_is_rejected_cleanly()
    {
        var good = SampleWorkbook.Build();
        var bad = good.Take(good.Length / 2).ToArray();
        Rejects("a.xlsx", bad);
    }
}

public class ImportPlannerTests
{
    private static string Hash(string tc) => "h:" + tc;
    private static ImportRowInput Row(int n, string member, string tc, string name = "Ali Veli", string phone = "5551230001", bool formula = false) =>
        new(n, member, name, tc, phone, formula);
    private static readonly string Tc1 = SampleWorkbook.Tc(1), Tc2 = SampleWorkbook.Tc(2), Tc3 = SampleWorkbook.Tc(3);

    private static IReadOnlyList<PlannedRow> Plan(IReadOnlyList<ImportRowInput> rows,
        ExistingHouseholdInfo[]? households = null, ExistingPersonInfo[]? persons = null, bool enforce = true)
    {
        households ??= []; persons ??= [];
        return ImportPlanner.Plan(rows, Hash, households.ToDictionary(h => h.MemberNo),
            persons.ToDictionary(p => p.NationalIdHash), persons.ToDictionary(p => p.Phone), enforce);
    }

    private static ExistingHouseholdInfo Existing(string member, string tc, string phone, string name = "Ali Veli") =>
        new(Guid.NewGuid(), member, name, Guid.NewGuid(), Hash(tc), phone, name);

    [Fact]
    public void New_valid_row_is_added()
    {
        var p = Assert.Single(Plan([Row(5, "CFT-001", Tc1)]));
        Assert.Equal(ImportAction.Add, p.Action);
        Assert.Equal("+905551230001", p.NormalizedPhone);
    }

    [Fact]
    public void Existing_member_with_same_tc_and_phone_updates_only_when_name_differs()
    {
        var h = Existing("CFT-001", Tc1, "+905551230001", "Eski Ad");
        Assert.Equal(ImportAction.Update, Plan([Row(5, "CFT-001", Tc1, "Yeni Ad")], [h]).Single().Action);
        var same = Existing("CFT-001", Tc1, "+905551230001", "Ali Veli");
        Assert.Equal(ImportAction.Unchanged, Plan([Row(5, "CFT-001", Tc1)], [same]).Single().Action);
    }

    [Fact]
    public void Existing_member_with_different_tc_or_phone_is_error_to_prevent_account_takeover()
    {
        var h = Existing("CFT-001", Tc1, "+905551230001");
        var diffTc = Plan([Row(5, "CFT-001", Tc2)], [h]).Single();
        Assert.Equal(ImportAction.Error, diffTc.Action);
        Assert.Contains(diffTc.Errors, e => e.Contains("sorumlu değişimi"));
        var diffPhone = Plan([Row(5, "CFT-001", Tc1, phone: "5559990000")], [h]).Single();
        Assert.Equal(ImportAction.Error, diffPhone.Action);
    }

    [Fact]
    public void Duplicate_member_tc_or_phone_inside_file_are_errors_for_all_involved_rows()
    {
        var plan = Plan([Row(5, "CFT-001", Tc1), Row(6, "CFT-001", Tc2, phone: "5551230002"),
                         Row(7, "CFT-003", Tc3, phone: "5551230003"), Row(8, "CFT-004", Tc3, phone: "5551230004"),
                         Row(9, "CFT-005", SampleWorkbook.Tc(5), phone: "0555 123 00 03")]);
        Assert.Equal([ImportAction.Error, ImportAction.Error, ImportAction.Error, ImportAction.Error, ImportAction.Error], plan.Select(p => p.Action));
    }

    [Fact]
    public void Tc_or_phone_belonging_to_other_person_is_error()
    {
        var owner = new ExistingPersonInfo(Guid.NewGuid(), Hash(Tc1), "+905559990000", false);
        Assert.Equal(ImportAction.Error, Plan([Row(5, "CFT-001", Tc1)], persons: [owner]).Single().Action);        // TC kayıtlı, telefon farklı
        var phoneOwner = new ExistingPersonInfo(Guid.NewGuid(), Hash(Tc2), "+905551230001", false);
        Assert.Equal(ImportAction.Error, Plan([Row(5, "CFT-001", Tc1)], persons: [phoneOwner]).Single().Action);   // telefon başkasında
        var responsible = new ExistingPersonInfo(Guid.NewGuid(), Hash(Tc1), "+905551230001", true);
        Assert.Equal(ImportAction.Error, Plan([Row(5, "CFT-001", Tc1)], persons: [responsible]).Single().Action);  // başka hanenin sorumlusu
        var free = new ExistingPersonInfo(Guid.NewGuid(), Hash(Tc1), "+905551230001", false);
        Assert.Equal(ImportAction.Add, Plan([Row(5, "CFT-001", Tc1)], persons: [free]).Single().Action);          // personel kişi: hane eklenir
    }

    [Fact]
    public void Field_validation_errors()
    {
        var plan = Plan([
            Row(5, "", Tc1), Row(6, "CFT 02", Tc1), Row(7, "CFT-3", "123"), Row(8, "CFT-4", Tc1, name: ""),
            Row(9, "CFT-5", Tc1, phone: "02121234567"), Row(10, "CFT-6", Tc1, formula: true)]);
        Assert.All(plan, p => Assert.Equal(ImportAction.Error, p.Action));
        Assert.All(plan, p => Assert.NotEmpty(p.Errors));
    }

    [Fact]
    public void Invalid_checksum_is_error_when_enforced_and_warning_otherwise()
    {
        var bad = "10000000147";
        var strict = Plan([Row(5, "CFT-001", bad)], enforce: true).Single();
        Assert.Equal(ImportAction.Error, strict.Action);
        var lenient = Plan([Row(5, "CFT-001", bad)], enforce: false).Single();
        Assert.Equal(ImportAction.Add, lenient.Action);
        Assert.NotEmpty(lenient.Warnings);
    }

    [Fact]
    public void Bad_format_tc_is_always_error_even_when_checksum_lenient() =>
        Assert.Equal(ImportAction.Error, Plan([Row(5, "CFT-001", "1234567890")], enforce: false).Single().Action);
}
