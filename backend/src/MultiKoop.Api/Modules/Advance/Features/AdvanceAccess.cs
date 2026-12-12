using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Advance.Domain;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Features;
using MultiKoop.Api.Modules.Ledger.Services;
using MultiKoop.Api.Modules.Settlement;

namespace MultiKoop.Api.Modules.Advance.Features;

/// <param name="RequestedByName">Talebi açan kişi (çiftçinin kendisi ya da onun adına işlem yapan personel).</param>
/// <param name="RequestedOnBehalf">Talep hane sorumlusu dışında biri (personel) tarafından, hane adına açıldı.</param>
/// <param name="DecidedByName">Onaylayan/reddeden; yalnızca personele döner (çiftçi kapsamında null).</param>
/// <param name="SelfApproved">"Kendi talebini onayladı" işareti; yalnızca personele döner.</param>
/// <param name="IsExpiredNow">Onaylı ama son ödeme anı geçti (süre dolumu işi durumu henüz Expired yapmamış olabilir); ödenemez.</param>
/// <param name="CanPay">Çağıran ödeyebilir mi (izin + onaylı + süresi dolmamış; kasa günü ayrıca kontrol edilir).</param>
/// <param name="CanCancel">Çağıran iptal edebilir mi.</param>
public sealed record AdvanceRequestDto(
    Guid Id, Guid HouseholdId, string MemberNo, string HouseholdName, decimal Amount, string? Note, AdvanceStatus Status,
    string? RequestedByName, DateTimeOffset RequestedAt, bool RequestedOnBehalf,
    string? DecidedByName, DateTimeOffset? DecidedAt, string? DecisionNote, bool? SelfApproved, DateTimeOffset? ExpiresAt, bool IsExpiredNow,
    DateTimeOffset? ExpiredAt, string? CancelledByName, DateTimeOffset? CancelledAt, string? CancelReason, string? PaidByName, DateTimeOffset? PaidAt,
    bool CanPay, bool CanCancel);

/// <summary>Onay kararı için bağlam: hanenin güncel dönemdeki bakiyesi (süt alacağı dahil) ve bu dönemde ödenmiş avanslar.</summary>
/// <param name="Balance">Güncel dönem kalemleri: ClosingBalance &gt; 0 kooperatif haneye borçlu; &lt; 0 hane kooperatife borçlu. MilkEarnings = dönemin süt alacağı.</param>
/// <param name="AdvancesPaidInPeriod">Güncel dönemde bu haneye ödenmiş avansların net toplamı (ters kayıtlar düşülmüş).</param>
public sealed record AdvanceDecisionContextDto(PeriodDto? Period, BalanceSummaryDto Balance, decimal AdvancesPaidInPeriod);

/// <param name="Context">Yalnızca onaylama / cari hesabı görme yetkisi olana; diğerlerinde null.</param>
public sealed record AdvanceDetailDto(AdvanceRequestDto Request, AdvanceDecisionContextDto? Context);

public sealed record RequestAdvanceResultDto(AdvanceRequestDto Request, bool AlreadyExisted);

internal static class AdvanceAccess
{
    public static ApiException NotFound() => new(ApiErrorCodes.NotFound, "Avans talebi bulunamadı.", StatusCodes.Status404NotFound);

    /// <summary>Personel (tüm talepleri görür): avans talebi/onay/ödeme yetkisi ya da cari hesabı görme.</summary>
    public static bool IsStaff(ICurrentUser user) =>
        user.HasAnyPermission(Perm.Advance.Request, Perm.Advance.Approve, Perm.Advance.Payout, Perm.Ledger.View);

    public static bool CanSeeContext(ICurrentUser user) => user.HasAnyPermission(Perm.Advance.Approve, Perm.Ledger.View);

    /// <summary>Çiftçi yalnızca kendi hanesinin talebini görür; başkasınınki "yok" gibi (404).</summary>
    public static void EnsureCanView(ICurrentUser user, Guid householdId)
    {
        if (IsStaff(user)) return;
        if (user.HasPermission(Perm.Advance.RequestOwn) && user.HouseholdId == householdId) return;
        throw NotFound();
    }

    public static ApiException InvalidState(string what, AdvanceStatus status) =>
        new(ApiErrorCodes.AdvanceInvalidState, $"{what} {StatusText(status)} bir avans için yapılamaz.", StatusCodes.Status409Conflict);

    public static string StatusText(AdvanceStatus s) => s switch
    {
        AdvanceStatus.Requested => "beklemede olan",
        AdvanceStatus.Approved => "onaylanmış",
        AdvanceStatus.Rejected => "reddedilmiş",
        AdvanceStatus.Paid => "ödenmiş",
        AdvanceStatus.Cancelled => "iptal edilmiş",
        AdvanceStatus.Expired => "süresi dolmuş",
        _ => s.ToString(),
    };

    public static async Task<int> ExpiryDays(AppDbContext db, IOptions<AdvanceOptions> options, CancellationToken ct)
    {
        var stored = await db.AdvanceSettings.AsNoTracking().Select(s => (int?)s.ExpiryDays).FirstOrDefaultAsync(ct);
        var days = stored ?? options.Value.DefaultExpiryDays;
        return AdvanceRules.IsValidExpiryDays(days) ? days : 7;
    }

    public static async Task<List<AdvanceRequestDto>> ToDtos(AppDbContext db, ICurrentUser user, IReadOnlyList<AdvanceRequest> rows, DateTimeOffset now, CancellationToken ct)
    {
        var staff = IsStaff(user);
        var hIds = rows.Select(r => r.HouseholdId).Distinct().ToList();
        var households = await db.Households.AsNoTracking().Where(h => hIds.Contains(h.Id)).Select(h => new { h.Id, h.MemberNo, h.DisplayName }).ToDictionaryAsync(h => h.Id, ct);
        var responsibleUsers = await db.HouseholdResponsibles.AsNoTracking().Where(r => hIds.Contains(r.HouseholdId) && r.ValidTo == null)
            .Join(db.Users, r => r.PersonId, u => u.PersonId, (r, u) => new { r.HouseholdId, UserId = u.Id }).ToDictionaryAsync(x => x.HouseholdId, x => x.UserId, ct);
        var uIds = rows.Select(r => r.RequestedByUserId)
            .Concat(rows.Where(r => r.DecidedByUserId != null).Select(r => r.DecidedByUserId!.Value))
            .Concat(rows.Where(r => r.CancelledByUserId != null).Select(r => r.CancelledByUserId!.Value))
            .Concat(rows.Where(r => r.PaidByUserId != null).Select(r => r.PaidByUserId!.Value)).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        string? Name(Guid? id) => id is { } g ? names.GetValueOrDefault(g) : null;
        var canPayPerm = user.HasPermission(Perm.Advance.Payout);
        var me = user.UserId;

        return rows.Select(r =>
        {
            var requestedByOwner = responsibleUsers.TryGetValue(r.HouseholdId, out var owner) && owner == r.RequestedByUserId;
            var cancelAllowed = me is { } m && AdvanceRules.EvaluateCancel(r.Status, m, r.RequestedByUserId,
                user.HasPermission(Perm.Advance.RequestOwn) && user.HouseholdId == r.HouseholdId) == AdvanceCancelDecision.Allowed
                && user.HasAnyPermission(Perm.Advance.RequestOwn, Perm.Advance.Request);
            return new AdvanceRequestDto(r.Id, r.HouseholdId, households.GetValueOrDefault(r.HouseholdId)?.MemberNo ?? "", households.GetValueOrDefault(r.HouseholdId)?.DisplayName ?? "",
                r.Amount, r.Note, r.Status, staff || r.RequestedByUserId == me ? Name(r.RequestedByUserId) : null, r.RequestedAt, !requestedByOwner,
                staff ? Name(r.DecidedByUserId) : null, r.DecidedAt, r.DecisionNote, staff ? r.SelfApproved : null, r.ExpiresAt,
                r.Status == AdvanceStatus.Approved && r.ExpiresAt is { } e && AdvanceRules.IsExpired(e, now),
                r.ExpiredAt, staff ? Name(r.CancelledByUserId) : null, r.CancelledAt, r.CancelReason, staff ? Name(r.PaidByUserId) : null, r.PaidAt,
                canPayPerm && AdvanceRules.IsPayable(r.Status, r.ExpiresAt, now), cancelAllowed);
        }).ToList();
    }

    public static async Task<AdvanceDecisionContextDto> LoadContext(AppDbContext db, IPeriodService periods, Guid householdId, DateTimeOffset now, CancellationToken ct)
    {
        var period = await periods.FindForDate(TurkeyTime.ToLocalDate(now), ct);
        if (period is null) return new AdvanceDecisionContextDto(null, BalanceSummaryDto.Empty, 0m);
        var summary = SettlementCalculator.CalculateOne(householdId, await LedgerAggregates.ForPeriod(db, period.Id, householdId, ct));
        // Avans ödemeleri (Payout, kaynak Advance) ve onların ters kayıtları (kaynak Ledger, orijinali Advance): net toplam.
        var paid = await db.LedgerEntries.AsNoTracking().Where(e => e.HouseholdId == householdId && e.PeriodId == period.Id && e.Category == LedgerCategory.Payout
                && (e.SourceModule == LedgerSources.Advance
                    || (e.ReversesEntryId != null && db.LedgerEntries.Any(o => o.Id == e.ReversesEntryId && o.SourceModule == LedgerSources.Advance))))
            .SumAsync(e => (decimal?)(e.Direction == LedgerDirection.Debit ? e.Amount : -e.Amount), ct) ?? 0m;
        return new AdvanceDecisionContextDto(LedgerAccess.ToDto(period), BalanceSummaryDto.From(summary), paid);
    }
}
