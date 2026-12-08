using System.IO.Compression;
using System.Xml;
using ClosedXML.Excel;
using MultiKoop.Api.Common.Errors;

namespace MultiKoop.Api.Common.Excel;

/// <summary>Excel içe aktarma güvenlik sınırları (<c>Import</c> yapılandırma bölümü).</summary>
public sealed class ExcelLimits
{
    public const string Section = "Import";
    public long MaxFileBytes { get; set; } = 5 * 1024 * 1024;
    /// <summary>Zip içindeki tüm girdilerin AÇILMIŞ toplam boyutu (zip bomb koruması; gerçekten okunarak ölçülür, başlıktaki boyuta güvenilmez).</summary>
    public long MaxUncompressedBytes { get; set; } = 50 * 1024 * 1024;
    public int MaxEntries { get; set; } = 200;
    /// <summary>Bir sayfadaki en fazla satır (başlıklar dahil).</summary>
    public int MaxRows { get; set; } = 5000;
    /// <summary>TC kontrol hanesi geçersizse: true = hata, false = uyarı. Boşsa ortama göre (Development/Testing uyarı, diğerleri hata).</summary>
    public bool? EnforceNationalIdChecksum { get; set; }
}

/// <summary>
/// Dosyayı ClosedXML'e vermeden ÖNCE kontrol eder: yalnızca .xlsx, boyut, zip yapısı, açılmış boyut ve sayfa başına satır sayısı.
/// Dış varlık (DTD) işlenmez. Hatalar kullanıcıya anlaşılır (Türkçe) ApiException olarak döner.
/// </summary>
public static class SafeXlsx
{
    private static ApiException Reject(string message) => new(ApiErrorCodes.BadRequest, message);

    public static XLWorkbook Open(string fileName, byte[] content, ExcelLimits limits)
    {
        Validate(fileName, content, limits);
        try { return new XLWorkbook(new MemoryStream(content, writable: false)); }
        catch (Exception ex) when (ex is not ApiException)
        {
            throw Reject("Excel dosyası okunamadı; dosya bozuk ya da desteklenmiyor.");
        }
    }

    public static void Validate(string fileName, byte[] content, ExcelLimits limits)
    {
        if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw Reject("Yalnızca .xlsx uzantılı Excel dosyaları kabul edilir.");
        if (content.Length == 0) throw Reject("Dosya boş.");
        if (content.Length > limits.MaxFileBytes)
            throw Reject($"Dosya çok büyük (en fazla {limits.MaxFileBytes / (1024 * 1024)} MB).");
        if (content.Length < 4 || content[0] != 'P' || content[1] != 'K' || content[2] != 3 || content[3] != 4)
            throw Reject("Dosya geçerli bir .xlsx değil.");

        ZipArchive zip;
        try { zip = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read); }
        catch (InvalidDataException) { throw Reject("Dosya geçerli bir .xlsx değil."); }

        using (zip)
        {
            if (zip.Entries.Count > limits.MaxEntries) throw Reject("Dosya beklenenden çok parça içeriyor.");
            var names = zip.Entries.Select(e => e.FullName).ToList();
            if (!names.Contains("[Content_Types].xml") || !names.Contains("xl/workbook.xml"))
                throw Reject("Dosya geçerli bir .xlsx değil.");
            if (names.Any(n => n.Contains("vbaProject", StringComparison.OrdinalIgnoreCase)))
                throw Reject("Makro içeren dosyalar kabul edilmez.");

            long total = 0;
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.Contains("..") || Path.IsPathRooted(entry.FullName))
                    throw Reject("Dosya geçersiz yol içeriyor.");
                try
                {
                    using var raw = entry.Open();
                    using var counting = new BudgetStream(raw, limits.MaxUncompressedBytes - total);
                    if (entry.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal))
                        CountRows(counting, limits.MaxRows);
                    else
                        counting.CopyTo(Stream.Null);
                    total += counting.BytesRead;
                }
                catch (BudgetExceededException)
                {
                    throw Reject("Dosyanın açılmış boyutu izin verilen sınırı aşıyor.");
                }
                catch (InvalidDataException) { throw Reject("Dosya bozuk."); }
                catch (XmlException) { throw Reject("Dosya bozuk."); }
            }
        }
    }

    private static void CountRows(Stream xml, int maxRows)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = false };
        using var reader = XmlReader.Create(xml, settings);
        var rows = 0;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "row" && ++rows > maxRows)
                throw Reject($"Sayfa çok fazla satır içeriyor (en fazla {maxRows}).");
        }
    }

    private sealed class BudgetExceededException : IOException;

    /// <summary>Okunan bayt sayısını sayar; bütçe aşılırsa durur.</summary>
    private sealed class BudgetStream(Stream inner, long budget) : Stream
    {
        public long BytesRead { get; private set; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            BytesRead += n;
            if (BytesRead > budget) throw new BudgetExceededException();
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
