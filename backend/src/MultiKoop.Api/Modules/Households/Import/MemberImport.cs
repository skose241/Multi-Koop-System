using MultiKoop.Api.Common.Excel;
using MultiKoop.Api.Common.Security;

namespace MultiKoop.Api.Modules.Households.Import;

public sealed record ImportRowInput(int RowNumber, string MemberNo, string FullName, string NationalId, string Phone, bool HasFormula);

/// <summary>
/// Üye listesi okuyucu. Beklenen sayfa "Ciftci_Uye_Listesi" (yoksa başlıkları içeren sayfa aranır); başlık satırı ilk ~15 satırda aranır.
/// Okunan sütunlar: Üye No/Kodu, TC, Ad Soyad, Telefon. Diğer sütunlar (Mahalle, Hesap Durumu, devir borcu vb.) YOK SAYILIR;
/// devir borcu mali veridir ve bu fazda içe aktarılmaz (Faz 2 açılış bakiyesi aynı yardımcıyı kullanacak).
/// </summary>
public static class MemberWorkbookReader
{
    public const string PreferredSheetName = "Ciftci_Uye_Listesi";

    public static readonly IReadOnlyList<ColumnSpec> Columns =
    [
        new("memberNo", "Üye Kodu", true, ["uyekodu", "uyeno", "uyenumarasi", "uyekod", "uyeid", "musterino", "uyenumara"], ["uyekod", "uyeno", "uyenum"]),
        new("nationalId", "TC Kimlik No", true, ["tc", "tckn", "kimlikno", "tcno"], ["tckimlik", "tcno", "tckn", "kimlikno"]),
        new("fullName", "Adı Soyadı", true, ["adsoyad", "adisoyadi", "isim", "uyeadi", "adi"], ["adsoyad", "adisoyad", "isimsoyisim"]),
        new("phone", "Cep Telefonu", true, ["telefon", "tel", "gsm", "cep"], ["telefon", "gsm", "ceptel", "cep"]),
    ];

    public static IReadOnlyList<ImportRowInput> Read(string fileName, byte[] content, ExcelLimits limits)
    {
        using var workbook = SafeXlsx.Open(fileName, content, limits);
        var located = WorkbookSheets.Find(workbook, [PreferredSheetName], Columns);
        var sheet = located.Sheet;
        var rows = new List<ImportRowInput>();
        var last = sheet.LastRowUsed()?.RowNumber() ?? located.HeaderRow;
        for (var r = located.HeaderRow + 1; r <= last; r++)
        {
            var (memberNo, f1) = WorkbookSheets.CellText(sheet.Cell(r, located.Columns["memberNo"]));
            var (tc, f2) = WorkbookSheets.CellText(sheet.Cell(r, located.Columns["nationalId"]));
            var (name, f3) = WorkbookSheets.CellText(sheet.Cell(r, located.Columns["fullName"]));
            var (phone, f4) = WorkbookSheets.CellText(sheet.Cell(r, located.Columns["phone"]));
            var formula = f1 || f2 || f3 || f4;
            if (!formula && memberNo.Length + tc.Length + name.Length + phone.Length == 0) continue; // boş satır
            rows.Add(new ImportRowInput(r, memberNo.ToUpperInvariant(), name, tc.Replace(" ", ""), phone, formula));
        }
        return rows;
    }
}

public enum ImportAction { Add, Update, Unchanged, Error }

public sealed record ExistingHouseholdInfo(
    Guid HouseholdId, string MemberNo, string DisplayName,
    Guid? ResponsiblePersonId, string? ResponsibleNationalIdHash, string? ResponsiblePhone, string? ResponsibleFullName);

/// <param name="UserInactive">Kişinin kullanıcı hesabı pasif: Excel aktarımı pasif hesabı açmaz (yalnızca ReactivateUser).</param>
public sealed record ExistingPersonInfo(Guid PersonId, string NationalIdHash, string Phone, bool IsActiveResponsible, bool UserInactive = false);

public sealed record PlannedRow(
    ImportRowInput Input, ImportAction Action, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings,
    string? NormalizedPhone, string? NationalIdHash, ExistingHouseholdInfo? Household, ExistingPersonInfo? Person);

/// <summary>
/// Saf (veritabanından bağımsız) içe aktarma kuralları. Var olan üye no'da yalnızca ad güncellenir; TC/telefon farklıysa HATA
/// (sorumlu değişimi ayrı komutla yapılır: hesap ele geçirme riski). Dosya içi tekrarlar (üye no, TC, telefon) hata.
/// </summary>
public static class ImportPlanner
{
    public const string InactiveUserMessage = "Bu kişinin kullanıcı hesabı pasif; önce kullanıcı yönetiminden yeniden aktifleştirin (Excel aktarımı pasif hesabı açmaz).";

    public static IReadOnlyList<PlannedRow> Plan(
        IReadOnlyList<ImportRowInput> rows,
        Func<string, string> hashNationalId,
        IReadOnlyDictionary<string, ExistingHouseholdInfo> householdsByMemberNo,
        IReadOnlyDictionary<string, ExistingPersonInfo> personsByHash,
        IReadOnlyDictionary<string, ExistingPersonInfo> personsByPhone,
        bool enforceNationalIdChecksum)
    {
        var dupMember = Duplicates(rows.Select(r => r.MemberNo));
        var dupTc = Duplicates(rows.Select(r => r.NationalId));
        var dupPhone = Duplicates(rows.Select(r => PhoneNumber.TryNormalize(r.Phone, out var p) ? p : ""));

        var result = new List<PlannedRow>(rows.Count);
        foreach (var row in rows)
        {
            var errors = new List<string>();
            var warnings = new List<string>();
            if (row.HasFormula) errors.Add("Hücre formül içeriyor; yalnızca değer kabul edilir.");

            if (row.MemberNo.Length == 0) errors.Add("Üye numarası boş.");
            else if (row.MemberNo.Length > 32 || !row.MemberNo.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
                errors.Add("Üye numarası geçersiz (harf, rakam, - _ . ; en fazla 32 karakter).");
            else if (dupMember.Contains(row.MemberNo)) errors.Add("Üye numarası dosyada birden fazla satırda var.");

            if (row.FullName.Length == 0) errors.Add("Ad soyad boş.");
            else if (row.FullName.Length > 150) errors.Add("Ad soyad en fazla 150 karakter olabilir.");

            string? hash = null;
            if (!NationalId.HasValidFormat(row.NationalId)) errors.Add("TC kimlik numarası 11 haneli rakam olmalı.");
            else
            {
                if (!NationalId.IsValid(row.NationalId))
                {
                    if (enforceNationalIdChecksum) errors.Add("TC kimlik numarası kontrol hanesi geçersiz.");
                    else warnings.Add("TC kimlik numarası kontrol hanesi geçersiz (bu ortamda uyarı).");
                }
                if (dupTc.Contains(row.NationalId)) errors.Add("TC kimlik numarası dosyada birden fazla satırda var.");
                hash = hashNationalId(row.NationalId);
            }

            string? phone = null;
            if (!PhoneNumber.TryNormalize(row.Phone, out var normalizedPhone)) errors.Add("Telefon geçerli bir cep telefonu değil.");
            else
            {
                phone = normalizedPhone;
                if (dupPhone.Contains(normalizedPhone)) errors.Add("Telefon dosyada birden fazla satırda var.");
            }

            ExistingHouseholdInfo? household = null;
            ExistingPersonInfo? person = null;
            var action = ImportAction.Add;

            if (errors.Count == 0)
            {
                householdsByMemberNo.TryGetValue(row.MemberNo, out household);
                if (household is not null)
                {
                    if (household.ResponsiblePersonId is null) errors.Add("Hanenin aktif sorumlusu yok; önce sorumlu atayın.");
                    else
                    {
                        if (household.ResponsibleNationalIdHash != hash)
                            errors.Add("Bu üye numarası farklı bir TC ile kayıtlı. TC değişikliği içe aktarmayla yapılamaz; sorumlu değişimini kullanın.");
                        if (household.ResponsiblePhone != phone)
                            errors.Add("Bu üye numarası farklı bir telefonla kayıtlı. Telefon değişikliği içe aktarmayla yapılamaz; sorumlu değişimini kullanın.");
                    }
                    if (errors.Count == 0)
                        action = household.DisplayName == row.FullName && household.ResponsibleFullName == row.FullName
                            ? ImportAction.Unchanged : ImportAction.Update;
                }
                else
                {
                    personsByHash.TryGetValue(hash!, out person);
                    if (person is not null)
                    {
                        if (person.Phone != phone) errors.Add("Bu TC için kayıtlı telefon farklı.");
                        else if (person.UserInactive) errors.Add(InactiveUserMessage);
                        else if (person.IsActiveResponsible) errors.Add("Bu kişi başka bir hanenin sorumlusu.");
                    }
                    else if (personsByPhone.ContainsKey(phone!)) errors.Add("Bu telefon başka bir kişiye kayıtlı.");
                }
            }

            result.Add(new PlannedRow(row, errors.Count > 0 ? ImportAction.Error : action, errors, warnings, phone, hash, household, person));
        }
        return result;
    }

    private static HashSet<string> Duplicates(IEnumerable<string> values) =>
        values.Where(v => v.Length > 0).GroupBy(v => v).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
}
