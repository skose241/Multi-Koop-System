using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Services;

namespace MultiKoop.Api.Modules.Settlement.Features;

/// <param name="RemainingBalance">Ödemeden sonra şimdiki dönemde hanenin kalan bakiyesi (alacak +).</param>
/// <param name="AlreadyExisted">Aynı <c>RequestId</c> ile gönderilen ödeme daha önce kaydedilmişti (tekrar yazılmadı).</param>
public sealed record PayoutResultDto(Guid EntryId, bool AlreadyExisted, decimal RemainingBalance);

/// <summary>
/// Çiftçiye ödemeyi kaydeder (muhasebe): ödeme bir cari kayıttır (borç yönünde; hanenin alacağını düşer). Kısmi ödeme mümkündür.
/// Ödeme, hanenin şimdiki dönemdeki ödenecek (artı) bakiyesini aşamaz. <c>RequestId</c> (isteğe bağlı) tekrar gönderimi güvenli yapar (idempotent).
/// </summary>
[RequirePermission(Perm.Settlement.PayoutRecord)]
public sealed record RecordPayoutCommand(Guid HouseholdId, decimal Amount, LedgerPaymentMethod Method, string? Description, Guid? RequestId)
    : ICommand<PayoutResultDto>, IOnBehalfOfHousehold
{
    public Guid? OnBehalfOfHouseholdId => HouseholdId;
}

internal sealed class RecordPayoutValidator : AbstractValidator<RecordPayoutCommand>
{
    public RecordPayoutValidator()
    {
        RuleFor(x => x.HouseholdId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0).WithName("Tutar").Must(Money.IsCents).WithMessage("Tutar en fazla kuruş (2 ondalık) hassasiyetinde olmalı.")
            .LessThan(1_000_000_000m);
        RuleFor(x => x.Method).IsInEnum();
        RuleFor(x => x.Description).MaximumLength(300);
    }
}

internal sealed class RecordPayoutHandler(AppDbContext db, ILedger ledger, IPeriodService periods, TimeProvider time)
    : ICommandHandler<RecordPayoutCommand, PayoutResultDto>
{
    public async Task<PayoutResultDto> Handle(RecordPayoutCommand c, CancellationToken ct)
    {
        if (!await db.Households.AnyAsync(h => h.Id == c.HouseholdId, ct))
            throw new ApiException(ApiErrorCodes.NotFound, "Hane bulunamadı.", StatusCodes.Status404NotFound);
        // Kilit sırası (AdvisoryLocks): dönem oluşturma -> hanenin ödeme kilidi -> kayıt anahtarı.
        var now = time.GetUtcNow(); // tek an: dönem hazırlama ve ödeme kaydı aynı değeri kullanır (gece yarısı sınırında kilit sırası bozulmaz)
        var period = await periods.EnsureForDate(TurkeyTime.ToLocalDate(now), ct);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.KeyFor($"payout|{c.HouseholdId}"), ct); // aynı hanenin ödemeleri/ters kayıtları sırayla (aşım kontrolü yarışmasın)

        var requestId = c.RequestId ?? Guid.NewGuid();
        var repeat = c.RequestId is not null && await db.LedgerEntries.AnyAsync(e =>
            e.SourceModule == LedgerSources.Settlement && e.SourceRecordId == requestId && e.Category == LedgerCategory.Payout && e.SourceRevision == 0, ct);
        if (!repeat)
        {
            var balance = SettlementCalculator.CalculateOne(c.HouseholdId, await LedgerAggregates.ForPeriod(db, period.Id, c.HouseholdId, ct)).ClosingBalance;
            if (c.Amount > balance)
                throw new ApiException(ApiErrorCodes.Conflict,
                    $"Ödeme tutarı hanenin ödenecek bakiyesini aşıyor (ödenebilecek: {Math.Max(balance, 0):N2} TL).", StatusCodes.Status409Conflict);
        }

        var result = await ledger.Append(new LedgerAppendRequest(c.HouseholdId, LedgerDirection.Debit, LedgerCategory.Payout, c.Amount,
            LedgerSources.Settlement, requestId, 0, null, null, null,
            string.IsNullOrWhiteSpace(c.Description) ? "Çiftçiye ödeme" : c.Description.Trim(), now, c.Method), ct);
        var remaining = SettlementCalculator.CalculateOne(c.HouseholdId, await LedgerAggregates.ForPeriod(db, period.Id, c.HouseholdId, ct)).ClosingBalance;
        return new PayoutResultDto(result.EntryId, result.AlreadyExisted, remaining);
    }
}
