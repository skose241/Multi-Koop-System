using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Excel;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Import;
using MultiKoop.Api.Modules.Ledger.Services;

namespace MultiKoop.Api.Modules.Ledger.Features;

public sealed record OpeningRowPreviewDto(
    int RowNumber, string MemberNo, string? HouseholdName, OpeningAction Action, LedgerDirection? Direction, decimal Amount,
    IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

/// <param name="TotalDebit">Hanelerin kooperatife toplam borcu (borç yazılacaklar).</param>
/// <param name="TotalCredit">Hanelerin toplam alacağı (alacak yazılacaklar).</param>
/// <param name="FileSha256">İncelenen dosyanın SHA-256 özeti; uygulama çağrısında aynen geri gönderilir (farklı dosya 409 ile reddedilir).</param>
public sealed record OpeningBalancePreviewDto(
    int AddCount, int SkipCount, int ErrorCount, decimal TotalDebit, decimal TotalCredit, bool CanApply, string FileSha256, IReadOnlyList<OpeningRowPreviewDto> Rows);

public sealed record OpeningBalanceResultDto(int AddedCount, int SkippedCount, decimal TotalDebit, decimal TotalCredit);

internal sealed class OpeningBalancePlannerService(AppDbContext db, IOptions<ExcelLimits> limits)
{
    public async Task<IReadOnlyList<OpeningPlanRow>> Plan(string fileName, byte[] content, CancellationToken ct)
    {
        var rows = OpeningBalanceReader.Read(fileName, content, limits.Value);
        var memberNos = rows.Select(r => r.MemberNo).Where(m => m.Length > 0).Distinct().ToList();
        var households = await db.Households.AsNoTracking().Where(h => memberNos.Contains(h.MemberNo))
            .Select(h => new { h.MemberNo, h.Id, h.DisplayName, Active = h.Status == Households.Domain.HouseholdStatus.Active }).ToListAsync(ct);
        var ids = households.Select(h => h.Id).ToList();

        var openings = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.Category == LedgerCategory.OpeningBalance && e.ReversesEntryId == null && ids.Contains(e.HouseholdId))
            .Select(e => new { e.Id, e.HouseholdId, e.SourceRevision }).ToListAsync(ct);
        var openingIds = openings.Select(o => o.Id).ToList();
        var reversed = (await db.LedgerEntries.AsNoTracking().Where(e => e.ReversesEntryId != null && openingIds.Contains(e.ReversesEntryId.Value))
            .Select(e => e.ReversesEntryId!.Value).ToListAsync(ct)).ToHashSet();
        var existing = openings.GroupBy(o => o.HouseholdId).ToDictionary(g => g.Key,
            g => new OpeningExisting(g.Any(o => !reversed.Contains(o.Id)), g.Max(o => o.SourceRevision) + 1));

        return OpeningBalancePlanner.Plan(rows,
            households.ToDictionary(h => h.MemberNo, h => new OpeningHousehold(h.Id, h.DisplayName, h.Active)), existing);
    }
}

/// <summary>Açılış bakiyesi Excel önizlemesi (veri yazmaz). Pozitif tutar hanenin borcu, negatif alacağıdır.</summary>
[RequirePermission(Perm.Ledger.OpeningBalanceImport)]
public sealed record PreviewOpeningBalanceImportQuery(string FileName, byte[] Content) : IQuery<OpeningBalancePreviewDto>;

internal sealed class PreviewOpeningBalanceImportHandler(OpeningBalancePlannerService planner)
    : IQueryHandler<PreviewOpeningBalanceImportQuery, OpeningBalancePreviewDto>
{
    public async Task<OpeningBalancePreviewDto> Handle(PreviewOpeningBalanceImportQuery q, CancellationToken ct)
    {
        var plan = await planner.Plan(q.FileName, q.Content, ct);
        var rows = plan.Select(p => new OpeningRowPreviewDto(p.Input.RowNumber, p.Input.MemberNo, p.DisplayName, p.Action, p.Direction, p.AbsAmount, p.Errors, p.Warnings)).ToList();
        var errors = plan.Count(p => p.Action == OpeningAction.Error);
        return new OpeningBalancePreviewDto(plan.Count(p => p.Action == OpeningAction.Add), plan.Count(p => p.Action == OpeningAction.Skip), errors,
            plan.Where(p => p.Direction == LedgerDirection.Debit).Sum(p => p.AbsAmount), plan.Where(p => p.Direction == LedgerDirection.Credit).Sum(p => p.AbsAmount),
            errors == 0 && plan.Any(p => p.Action == OpeningAction.Add), ImportFileHash.Compute(q.Content), rows);
    }
}

/// <summary>
/// Açılış bakiyelerini deftere yazar (hepsi ya da hiçbiri; hata varsa hiçbir şey yazılmaz). Kayıtlar şimdiki açık döneme girer.
/// Aynı hane için ikinci kez aktarım engellenir: düzeltme için önce kayıt ters çevrilir (ters kayıt sonrası yeniden aktarım mümkündür).
/// </summary>
[RequirePermission(Perm.Ledger.OpeningBalanceImport)]
public sealed record ApplyOpeningBalanceImportCommand(string FileName, byte[] Content, string ExpectedSha256) : ICommand<OpeningBalanceResultDto>;

internal sealed class ApplyOpeningBalanceImportHandler(OpeningBalancePlannerService planner, ILedger ledger, IAuditContext audit)
    : ICommandHandler<ApplyOpeningBalanceImportCommand, OpeningBalanceResultDto>
{
    public async Task<OpeningBalanceResultDto> Handle(ApplyOpeningBalanceImportCommand c, CancellationToken ct)
    {
        ImportFileHash.EnsureMatches(c.ExpectedSha256, c.Content);
        var plan = await planner.Plan(c.FileName, c.Content, ct);
        if (plan.Count == 0) throw new ApiException(ApiErrorCodes.BadRequest, "Dosyada içe aktarılacak satır yok.");
        var failed = plan.Where(p => p.Action == OpeningAction.Error).ToList();
        if (failed.Count > 0)
            throw new RequestValidationException(failed.Take(100).ToDictionary(p => $"satir{p.Input.RowNumber}", p => p.Errors.ToArray()));

        var add = plan.Where(p => p.Action == OpeningAction.Add).ToList();
        var requests = add.Select(p => new LedgerAppendRequest(p.HouseholdId!.Value, p.Direction!.Value, LedgerCategory.OpeningBalance, p.AbsAmount,
            LedgerSources.OpeningBalance, p.HouseholdId.Value, p.Revision, null, null, null, "Açılış bakiyesi (Excel içe aktarma)", null)).ToList();
        if (requests.Count > 0) await ledger.AppendMany(requests, ct);

        var debit = add.Where(p => p.Direction == LedgerDirection.Debit).Sum(p => p.AbsAmount);
        var credit = add.Where(p => p.Direction == LedgerDirection.Credit).Sum(p => p.AbsAmount);
        audit.Details = new AuditDetails { Summary = $"Açılış bakiyesi aktarımı: {add.Count} hane, toplam borç {debit:N2}, toplam alacak {credit:N2}." };
        return new OpeningBalanceResultDto(add.Count, plan.Count(p => p.Action == OpeningAction.Skip), debit, credit);
    }
}
