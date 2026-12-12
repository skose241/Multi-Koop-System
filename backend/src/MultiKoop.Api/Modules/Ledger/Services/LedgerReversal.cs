using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Ledger.Domain;

namespace MultiKoop.Api.Modules.Ledger.Services;

/// <summary>
/// Kaynak modülü olan (veresiye, avans ödemesi) kayıtların ters kaydı için ORTAK dönem kuralı: orijinalin dönemi AÇIKSA ters kayıt o döneme,
/// kilitliyse güncel döneme yazılır. Veresiye iptali, genel ters kayıt yolu ve avans ödemesinin geri alınması aynı sonucu verir.
/// Çağıran, kaynak kilidini ve dönem hazırlamayı (AdvisoryLocks sırası) önceden yapmış olmalıdır.
/// </summary>
internal static class LedgerReversal
{
    public static async Task<LedgerAppendResult> ReverseFollowingPeriodRule(AppDbContext db, ILedger ledger, Guid entryId, string reason, CancellationToken ct)
    {
        var originalPeriodOpen = await db.LedgerEntries.AsNoTracking().Where(e => e.Id == entryId)
            .Join(db.SettlementPeriods, e => e.PeriodId, p => p.Id, (_, p) => p.Status).FirstAsync(ct) == PeriodStatus.Open;
        return originalPeriodOpen ? await ledger.ReverseInSamePeriod(entryId, reason, ct) : await ledger.Reverse(entryId, reason, ct);
    }
}
