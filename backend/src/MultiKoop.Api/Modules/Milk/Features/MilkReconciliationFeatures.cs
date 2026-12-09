using ClosedXML.Excel;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Features;
using MultiKoop.Api.Modules.Ledger.Services;
using MultiKoop.Api.Modules.Settlement;

namespace MultiKoop.Api.Modules.Milk.Features;

/// <param name="TotalKg">Süt kayıtlarındaki geçerli (düzeltilmiş) kg toplamı.</param>
/// <param name="LedgerKg">Cari hesapta süt alacağı kayıtlarının net kg'ı (ters kayıtlar düşülmüş). Farklıysa <c>HasDifference</c>.</param>
/// <param name="MilkEarnings">Süt alacağı (cari hesap).</param>
/// <param name="ClosingBalance">Hakediş: devir + süt alacağı - kesintiler - ödemeler (dönem açıksa güncel hesap).</param>
public sealed record ReconciliationRowDto(
    Guid HouseholdId, string MemberNo, string DisplayName, int RecordCount, decimal TotalKg, decimal LedgerKg, bool HasDifference,
    decimal CarryIn, decimal MilkEarnings, decimal Deductions, decimal Payouts, decimal ClosingBalance);

public sealed record ReconciliationTotalsDto(
    int HouseholdCount, int RecordCount, decimal TotalKg, decimal LedgerKg, decimal MilkEarnings, decimal Deductions, decimal Payouts, decimal ClosingBalance);

public sealed record MilkReconciliationDto(PeriodDto Period, PagedResult<ReconciliationRowDto> Rows, ReconciliationTotalsDto Totals);

internal sealed class ReconciliationBuilder(AppDbContext db)
{
    public async Task<(PeriodDto Period, List<ReconciliationRowDto> Rows)> Build(Guid periodId, string? search, CancellationToken ct)
    {
        var period = await db.SettlementPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Dönem bulunamadı.", StatusCodes.Status404NotFound);

        var calc = (await LedgerAggregates.ForPeriod(db, period.Id, null, ct)).GroupBy(e => e.HouseholdId)
            .ToDictionary(g => g.Key, g => SettlementCalculator.CalculateOne(g.Key, g));
        var records = await db.MilkRecords.AsNoTracking().Where(r => r.CollectionDate >= period.StartDate && r.CollectionDate <= period.EndDate)
            .GroupBy(r => r.HouseholdId).Select(g => new { HouseholdId = g.Key, Count = g.Count(), Kg = g.Sum(r => r.CorrectedKg ?? r.ReadKg) })
            .ToDictionaryAsync(x => x.HouseholdId, ct);
        var ledgerKg = await db.LedgerEntries.AsNoTracking().Where(e => e.PeriodId == period.Id && e.Category == LedgerCategory.MilkEarning)
            .GroupBy(e => e.HouseholdId).Select(g => new { HouseholdId = g.Key, Kg = g.Sum(e => e.Direction == LedgerDirection.Credit ? (e.Quantity ?? 0m) : -(e.Quantity ?? 0m)) })
            .ToDictionaryAsync(x => x.HouseholdId, x => x.Kg, ct);

        var ids = calc.Keys.Concat(records.Keys).Concat(ledgerKg.Keys).Distinct().ToList();
        var households = await db.Households.AsNoTracking().Where(h => ids.Contains(h.Id)).Select(h => new { h.Id, h.MemberNo, h.DisplayName }).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            households = households.Where(h => h.MemberNo.Contains(s, StringComparison.OrdinalIgnoreCase) || h.DisplayName.Contains(s, StringComparison.CurrentCultureIgnoreCase)).ToList();
        }

        var rows = households.OrderBy(h => h.MemberNo, StringComparer.Ordinal).Select(h =>
        {
            var c = calc.GetValueOrDefault(h.Id) ?? new HouseholdSettlement(h.Id, 0, 0, 0, 0, 0);
            var rec = records.GetValueOrDefault(h.Id);
            var kg = rec?.Kg ?? 0m;
            var lkg = ledgerKg.GetValueOrDefault(h.Id);
            return new ReconciliationRowDto(h.Id, h.MemberNo, h.DisplayName, rec?.Count ?? 0, kg, lkg, kg != lkg,
                c.CarryIn, c.MilkEarnings, c.Deductions, c.Payouts, c.ClosingBalance);
        }).ToList();
        return (LedgerAccess.ToDto(period), rows);
    }

    public static ReconciliationTotalsDto Totals(IReadOnlyList<ReconciliationRowDto> rows) =>
        new(rows.Count, rows.Sum(r => r.RecordCount), rows.Sum(r => r.TotalKg), rows.Sum(r => r.LedgerKg), rows.Sum(r => r.MilkEarnings),
            rows.Sum(r => r.Deductions), rows.Sum(r => r.Payouts), rows.Sum(r => r.ClosingBalance));
}

/// <summary>
/// Mutabakat raporu: dönem bazında hane başına toplam kg, süt alacağı, kesintiler ve hakediş (demo sürecinde mevcut sistemle karşılaştırma için).
/// Yalnızca mali izinli roller (raporlar izni: muhasebe + yönetim kurulu). Süt kayıtlarındaki kg ile cari hesaptaki kg ayrıca verilir; fark işaretlenir.
/// </summary>
[RequirePermission(Perm.Reports.View)]
public sealed record GetMilkReconciliationQuery(Guid PeriodId, string? Search, int Page = 1, int PageSize = 50) : IQuery<MilkReconciliationDto>;

internal sealed class GetMilkReconciliationHandler(AppDbContext db) : IQueryHandler<GetMilkReconciliationQuery, MilkReconciliationDto>
{
    public async Task<MilkReconciliationDto> Handle(GetMilkReconciliationQuery q, CancellationToken ct)
    {
        var (period, all) = await new ReconciliationBuilder(db).Build(q.PeriodId, q.Search, ct);
        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        return new MilkReconciliationDto(period, new PagedResult<ReconciliationRowDto>(all.Skip((page - 1) * size).Take(size).ToList(), page, size, all.Count),
            ReconciliationBuilder.Totals(all)); // toplamlar süzgece uyan TÜM satırlar üzerindendir
    }
}

public sealed record FileResultDto(string FileName, string ContentType, byte[] Content);

/// <summary>
/// Mutabakat raporunu Excel (.xlsx) olarak üretir. Mali veri çıkışı olduğundan KOMUT olarak çalışır (kim indirdi audit'e yazılır).
/// </summary>
[RequirePermission(Perm.Reports.View)]
public sealed record ExportMilkReconciliationCommand(Guid PeriodId) : ICommand<FileResultDto>;

internal sealed class ExportMilkReconciliationValidator : AbstractValidator<ExportMilkReconciliationCommand>
{
    public ExportMilkReconciliationValidator() => RuleFor(x => x.PeriodId).NotEmpty();
}

internal sealed class ExportMilkReconciliationHandler(AppDbContext db, TimeProvider time, IAuditContext audit) : ICommandHandler<ExportMilkReconciliationCommand, FileResultDto>
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public async Task<FileResultDto> Handle(ExportMilkReconciliationCommand c, CancellationToken ct)
    {
        var (period, rows) = await new ReconciliationBuilder(db).Build(c.PeriodId, null, ct);
        var totals = ReconciliationBuilder.Totals(rows);
        audit.Details = new AuditDetails { Summary = $"Mutabakat raporu dışa aktarıldı: {period.StartDate:dd.MM.yyyy} - {period.EndDate:dd.MM.yyyy}, {rows.Count} hane" };

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Mutabakat");
        ws.Cell(1, 1).Value = "Süt mutabakat raporu";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(2, 1).Value = $"Dönem: {period.StartDate:dd.MM.yyyy} - {period.EndDate:dd.MM.yyyy} ({(period.Status == PeriodStatus.Closed ? "kapalı" : "açık; değerler güncel hesaptır")})";
        ws.Cell(3, 1).Value = $"Oluşturulma: {TurkeyTime.ToLocalDate(time.GetUtcNow()):dd.MM.yyyy}. Bu döküm yasal fatura değil işlem dökümüdür.";

        string[] headers = ["Üye No", "Ad", "Kayıt sayısı", "Toplam kg", "Cari kg", "Devir", "Süt alacağı", "Kesintiler", "Ödemeler", "Hakediş (kapanış)", "Not"];
        for (var i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cell(5, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightGray;
        }
        var r = 6;
        foreach (var row in rows)
        {
            ws.Cell(r, 1).Value = Safe(row.MemberNo);
            ws.Cell(r, 2).Value = Safe(row.DisplayName);
            ws.Cell(r, 3).Value = row.RecordCount;
            ws.Cell(r, 4).Value = row.TotalKg;
            ws.Cell(r, 5).Value = row.LedgerKg;
            ws.Cell(r, 6).Value = row.CarryIn;
            ws.Cell(r, 7).Value = row.MilkEarnings;
            ws.Cell(r, 8).Value = row.Deductions;
            ws.Cell(r, 9).Value = row.Payouts;
            ws.Cell(r, 10).Value = row.ClosingBalance;
            ws.Cell(r, 11).Value = row.HasDifference ? "Süt kaydı kg ile cari kg farklı" : "";
            r++;
        }
        ws.Cell(r, 1).Value = "TOPLAM";
        ws.Cell(r, 3).Value = totals.RecordCount;
        ws.Cell(r, 4).Value = totals.TotalKg;
        ws.Cell(r, 5).Value = totals.LedgerKg;
        ws.Cell(r, 7).Value = totals.MilkEarnings;
        ws.Cell(r, 8).Value = totals.Deductions;
        ws.Cell(r, 9).Value = totals.Payouts;
        ws.Cell(r, 10).Value = totals.ClosingBalance;
        ws.Row(r).Style.Font.Bold = true;
        ws.Range(6, 4, r, 5).Style.NumberFormat.Format = "#,##0.000";
        ws.Range(6, 6, r, 10).Style.NumberFormat.Format = "#,##0.00";
        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return new FileResultDto($"sut-mutabakat-{period.StartDate:yyyyMMdd}-{period.EndDate:yyyyMMdd}.xlsx", ContentType, ms.ToArray());
    }

    /// <summary>Excel formül enjeksiyonu: =, +, -, @, sekme, satır başı ile başlayan metin kesme işaretiyle metne çevrilir.</summary>
    internal static string Safe(string text) => text.Length > 0 && "=+-@\t\r".Contains(text[0]) ? "'" + text : text;
}
