using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using MultiKoop.Api.Common.Errors;

namespace MultiKoop.Api.Common.Excel;

/// <summary>Mantıksal sütun: <see cref="Key"/>, kabul edilen tam adlar (normalize) ve "içerir" belirteçleri.</summary>
public sealed record ColumnSpec(string Key, string DisplayName, bool Required, string[] ExactAliases, string[] ContainsTokens);

public sealed record LocatedSheet(IXLWorksheet Sheet, int HeaderRow, IReadOnlyDictionary<string, int> Columns);

/// <summary>
/// Esnek sayfa/başlık bulma (üye içe aktarma ve Faz 2 açılış bakiyesi içe aktarma ortak kullanır): sayfa adı tercih edilir ama zorunlu değildir;
/// başlık satırı ilk satırlarda aranır; sütunlar Türkçe harf/boşluk/noktalama farkına dayanıklı eşleşir.
/// </summary>
public static class WorkbookSheets
{
    public const int HeaderSearchRows = 15;

    /// <summary>"Üye Kodu", "UYE_KODU", "uye kodu" -> "uyekodu". Türkçe harfler ASCII'ye, harf/rakam dışı her şey atılır.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.Trim())
        {
            var c = ch switch
            {
                'ı' or 'İ' or 'I' => 'i', 'ş' or 'Ş' => 's', 'ğ' or 'Ğ' => 'g', 'ç' or 'Ç' => 'c', 'ö' or 'Ö' => 'o', 'ü' or 'Ü' => 'u',
                _ => char.ToLowerInvariant(ch),
            };
            if (char.IsAsciiLetterOrDigit(c)) sb.Append(c);
        }
        return sb.ToString();
    }

    public static bool Matches(ColumnSpec spec, string header)
    {
        var n = Normalize(header);
        if (n.Length == 0) return false;
        return spec.ExactAliases.Contains(n) || spec.ContainsTokens.Any(t => n.Contains(t, StringComparison.Ordinal));
    }

    /// <summary>
    /// Sayfayı bulur: önce <paramref name="preferredSheetNames"/>, yoksa tüm sayfalar taranır. Zorunlu sütunların hepsini içeren ilk başlık
    /// satırı seçilir. Bulunamazsa, en çok eşleşen adaya göre eksik sütunları söyleyen anlaşılır hata fırlatır.
    /// </summary>
    public static LocatedSheet Find(IXLWorkbook workbook, string[] preferredSheetNames, IReadOnlyList<ColumnSpec> specs)
    {
        var preferred = preferredSheetNames.Select(Normalize).ToHashSet();
        var sheets = workbook.Worksheets
            .OrderByDescending(s => preferred.Contains(Normalize(s.Name))).ToList();

        (IXLWorksheet Sheet, int Row, Dictionary<string, int> Cols, int Score)? best = null;
        foreach (var sheet in sheets)
        {
            var last = Math.Min(sheet.LastRowUsed()?.RowNumber() ?? 0, HeaderSearchRows);
            for (var r = 1; r <= last; r++)
            {
                var cols = MapRow(sheet, r, specs);
                var score = specs.Count(s => cols.ContainsKey(s.Key));
                if (specs.Where(s => s.Required).All(s => cols.ContainsKey(s.Key)))
                    return new LocatedSheet(sheet, r, cols);
                if (score > 0 && (best is null || score > best.Value.Score)) best = (sheet, r, cols, score);
            }
        }

        if (best is { } b)
        {
            var missing = specs.Where(s => s.Required && !b.Cols.ContainsKey(s.Key)).Select(s => s.DisplayName);
            throw new ApiException(ApiErrorCodes.BadRequest,
                $"'{b.Sheet.Name}' sayfasında eksik zorunlu sütun: {string.Join(", ", missing)}.");
        }
        throw new ApiException(ApiErrorCodes.BadRequest,
            "Üye listesi sayfası bulunamadı. Beklenen sütunlar: " + string.Join(", ", specs.Where(s => s.Required).Select(s => s.DisplayName)) + ".");
    }

    private static Dictionary<string, int> MapRow(IXLWorksheet sheet, int row, IReadOnlyList<ColumnSpec> specs)
    {
        var result = new Dictionary<string, int>();
        var lastCol = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        for (var c = 1; c <= Math.Min(lastCol, 60); c++)
        {
            var cell = sheet.Cell(row, c);
            if (cell.HasFormula || cell.IsEmpty()) continue;
            var text = cell.Value.IsText ? cell.Value.GetText() : "";
            foreach (var spec in specs)
                if (!result.ContainsKey(spec.Key) && Matches(spec, text)) { result[spec.Key] = c; break; }
        }
        return result;
    }

    /// <summary>Hücre metni: sayı ise tam sayı biçiminde (bilimsel gösterim yok), metin ise kırpılmış. Formül varsa işaretlenir (değerlendirilmez).</summary>
    public static (string Text, bool HasFormula) CellText(IXLCell cell)
    {
        if (cell.HasFormula) return ("", true);
        var v = cell.Value;
        if (v.IsBlank) return ("", false);
        if (v.IsNumber)
        {
            var n = v.GetNumber();
            return (n == Math.Floor(n) ? n.ToString("0", CultureInfo.InvariantCulture) : n.ToString(CultureInfo.InvariantCulture), false);
        }
        if (v.IsText) return (v.GetText().Trim(), false);
        return (v.ToString(CultureInfo.InvariantCulture).Trim(), false);
    }
}
