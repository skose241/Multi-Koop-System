using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Excel;
using MultiKoop.Api.Modules.Households.Import;
using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.Api.Modules.Ledger.Import;

/// <param name="Amount">Hücreden okunan değer (işaretli); boş hücre null. Pozitif = hanenin kooperatife borcu, negatif = hanenin alacağı.</param>
public sealed record OpeningBalanceRowInput(int RowNumber, string MemberNo, decimal? Amount, string? ParseError, bool HasFormula);

/// <summary>Esnek TL tutarı ayrıştırıcı (Türkçe biçim öncelikli: "1.234,56"). Belirsizlikte hata verir, tahmin yürütmez.</summary>
public static class MoneyParser
{
    private static readonly Regex ThousandsDots = new(@"^\d{1,3}(\.\d{3})+$", RegexOptions.Compiled);

    public static bool TryParse(string? text, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Replace("TL", "", StringComparison.OrdinalIgnoreCase).Replace("₺", "").Replace(" ", "").Replace(" ", "").Trim();
        if (s.Length == 0) return false;
        var negative = false;
        if (s.StartsWith('(') && s.EndsWith(')')) { negative = true; s = s[1..^1]; }
        else if (s.StartsWith('-')) { negative = true; s = s[1..]; }
        else if (s.StartsWith('+')) s = s[1..];
        if (s.Length == 0 || !s.All(ch => char.IsAsciiDigit(ch) || ch is '.' or ',')) return false;

        if (s.Contains(',') && s.Contains('.'))
        {
            var decimalSep = s.LastIndexOf(',') > s.LastIndexOf('.') ? ',' : '.';
            var thousandSep = decimalSep == ',' ? '.' : ',';
            if (s.Count(ch => ch == decimalSep) != 1) return false;
            var integerPart = s[..s.IndexOf(decimalSep)];
            if (!Regex.IsMatch(integerPart, @"^\d{1,3}(\" + thousandSep + @"\d{3})+$")) return false; // binlik ayracı düzgün gruplanmalı
            s = s.Replace(thousandSep.ToString(), "").Replace(decimalSep, '.');
        }
        else if (s.Contains(','))
        {
            if (s.Count(ch => ch == ',') != 1) return false;
            s = s.Replace(',', '.');
        }
        else if (s.Contains('.'))
        {
            if (ThousandsDots.IsMatch(s)) s = s.Replace(".", "");
            else if (s.Count(ch => ch == '.') != 1) return false;
        }
        if (!decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)) return false;
        value = negative ? -parsed : parsed;
        return true;
    }
}

/// <summary>
/// Açılış bakiyesi okuyucu: üye listesi sayfasındaki "Üye Kodu" ve "Önceki Dönem Devir Borcu" sütunlarını okur (üye içe aktarmayla aynı dosya
/// güvenliği ve esnek başlık bulma). Başka sütunlar (TC, telefon vb.) okunmaz.
/// </summary>
public static class OpeningBalanceReader
{
    public static readonly IReadOnlyList<ColumnSpec> Columns =
    [
        MemberWorkbookReader.Columns.First(c => c.Key == "memberNo"),
        new("amount", "Önceki Dönem Devir Borcu", true,
            ["oncekidonemdevirborcu", "devirborcu", "devirborc", "oncekidonemdevir", "devirbakiye", "acilisbakiyesi", "acilisbakiye"],
            ["devirborc", "devirbakiye", "acilisbakiye", "oncekidonemdevir"]),
    ];

    public static IReadOnlyList<OpeningBalanceRowInput> Read(string fileName, byte[] content, ExcelLimits limits)
    {
        using var workbook = SafeXlsx.Open(fileName, content, limits);
        var located = WorkbookSheets.Find(workbook, [MemberWorkbookReader.PreferredSheetName], Columns);
        var sheet = located.Sheet;
        var rows = new List<OpeningBalanceRowInput>();
        var last = sheet.LastRowUsed()?.RowNumber() ?? located.HeaderRow;
        for (var r = located.HeaderRow + 1; r <= last; r++)
        {
            var (memberNo, f1) = WorkbookSheets.CellText(sheet.Cell(r, located.Columns["memberNo"]));
            var amountCell = sheet.Cell(r, located.Columns["amount"]);
            var formula = f1 || amountCell.HasFormula;
            decimal? amount = null;
            string? error = null;
            if (!amountCell.HasFormula && !amountCell.Value.IsBlank)
            {
                if (amountCell.Value.IsNumber)
                    amount = Convert.ToDecimal(amountCell.Value.GetNumber());
                else
                {
                    var (text, _) = WorkbookSheets.CellText(amountCell);
                    if (text.Length > 0)
                    {
                        if (MoneyParser.TryParse(text, out var parsed)) amount = parsed;
                        else error = "Tutar okunamadı (örn. 1.234,56).";
                    }
                }
            }
            if (!formula && memberNo.Length == 0 && amount is null && error is null) continue; // boş satır
            rows.Add(new OpeningBalanceRowInput(r, memberNo.ToUpperInvariant(), amount, error, formula));
        }
        return rows;
    }
}

public enum OpeningAction { Add, Skip, Error }

public sealed record OpeningHousehold(Guid Id, string DisplayName, bool Active);

/// <param name="HasActive">Bu hane için açılış bakiyesi daha önce aktarılmış ve ters çevrilmemiş.</param>
/// <param name="NextRevision">Önceki açılış kayıtları ters çevrilmişse yeniden aktarım için bir sonraki revizyon.</param>
public sealed record OpeningExisting(bool HasActive, int NextRevision);

public sealed record OpeningPlanRow(
    OpeningBalanceRowInput Input, OpeningAction Action, Guid? HouseholdId, string? DisplayName, LedgerDirection? Direction,
    decimal AbsAmount, int Revision, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

/// <summary>
/// Saf (veritabanından bağımsız) planlama. Kurallar: yalnızca var olan üye numarası; dosyada üye no tekrarı hata; tutar en fazla 2 ondalık;
/// sıfır/boş tutar atlanır; AYNI HANE İÇİN TEKRAR AKTARIM engellenir (önceki açılış kaydı ters çevrilmedikçe); pozitif = borç, negatif = alacak.
/// </summary>
public static class OpeningBalancePlanner
{
    public const decimal MaxAbsAmount = 100_000_000m;
    public const string AlreadyImported = "Bu hane için açılış bakiyesi zaten aktarılmış; düzeltmek için önce o kaydı ters çevirin.";

    public static IReadOnlyList<OpeningPlanRow> Plan(
        IReadOnlyList<OpeningBalanceRowInput> rows,
        IReadOnlyDictionary<string, OpeningHousehold> householdsByMemberNo,
        IReadOnlyDictionary<Guid, OpeningExisting> existingByHousehold)
    {
        var dup = rows.Where(r => r.MemberNo.Length > 0).GroupBy(r => r.MemberNo).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var result = new List<OpeningPlanRow>(rows.Count);
        foreach (var row in rows)
        {
            var errors = new List<string>();
            var warnings = new List<string>();
            OpeningHousehold? household = null;
            if (row.HasFormula) errors.Add("Formül içeren hücreler kabul edilmez; değer olarak yapıştırın.");
            if (row.MemberNo.Length == 0) errors.Add("Üye numarası boş.");
            else if (dup.Contains(row.MemberNo)) errors.Add("Üye numarası dosyada birden fazla satırda var.");
            else if (!householdsByMemberNo.TryGetValue(row.MemberNo, out household)) errors.Add("Bu üye numarasıyla kayıtlı hane yok.");
            if (row.ParseError is not null) errors.Add(row.ParseError);
            if (row.Amount is { } a)
            {
                if (!Money.IsCents(a)) errors.Add("Tutar en fazla 2 ondalık basamaklı olmalı.");
                else if (Math.Abs(a) > MaxAbsAmount) errors.Add("Tutar izin verilen üst sınırı aşıyor.");
            }

            var revision = 0;
            if (errors.Count == 0 && household is not null && row.Amount is { } amount && amount != 0)
            {
                if (existingByHousehold.TryGetValue(household.Id, out var ex))
                {
                    if (ex.HasActive) errors.Add(AlreadyImported);
                    revision = ex.NextRevision;
                }
                if (!household.Active) warnings.Add("Hane pasif.");
            }

            if (errors.Count > 0)
                result.Add(new OpeningPlanRow(row, OpeningAction.Error, household?.Id, household?.DisplayName, null, 0, 0, errors, warnings));
            else if (row.Amount is null or 0)
                result.Add(new OpeningPlanRow(row, OpeningAction.Skip, household?.Id, household?.DisplayName, null, 0, 0, errors, warnings));
            else
                result.Add(new OpeningPlanRow(row, OpeningAction.Add, household!.Id, household.DisplayName,
                    row.Amount > 0 ? LedgerDirection.Debit : LedgerDirection.Credit, Math.Abs(row.Amount!.Value), revision, errors, warnings));
        }
        return result;
    }
}
