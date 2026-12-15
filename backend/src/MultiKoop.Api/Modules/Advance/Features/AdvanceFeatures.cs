using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Advance.Domain;
using MultiKoop.Api.Modules.Cash.Domain;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Services;
using MultiKoop.Api.Modules.Notifications;

namespace MultiKoop.Api.Modules.Advance.Features;

// ---- Talep ----
/// <summary>
/// Avans talebi açar. Çiftçi kendi hanesi adına (<c>Advance.Request.Own</c>, hane vermesi gerekmez), personel çiftçi adına (<c>Advance.Request</c>, hane zorunlu;
/// "kim adına" audit'te ayrı kaydedilir). Tutar sıfırdan büyük, üst sınır yok; hanenin aynı anda tek açık (beklemede/onaylı) talebi olur; pasif haneye talep açılmaz.
/// İstemci UUID'si (isteğe bağlı) idempotent: aynı UUID + aynı veri = mevcut talep.
/// </summary>
[RequirePermission(Perm.Advance.RequestOwn, Perm.Advance.Request)]
public sealed record RequestAdvanceCommand(Guid? ClientId, Guid? HouseholdId, decimal Amount, string? Note) : ICommand<RequestAdvanceResultDto>, IOnBehalfOfHousehold
{
    public Guid? OnBehalfOfHouseholdId => HouseholdId;
}

internal sealed class RequestAdvanceValidator : AbstractValidator<RequestAdvanceCommand>
{
    public RequestAdvanceValidator(IOptions<AdvanceOptions> options)
    {
        RuleFor(x => x.Amount).Must(a => AdvanceRules.ValidateAmount(a, options.Value.MaxAmount) is null)
            .WithMessage(x => AdvanceRules.ValidateAmount(x.Amount, options.Value.MaxAmount) ?? "");
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

internal sealed class RequestAdvanceHandler(AppDbContext db, ICurrentUser user, IAuditContext audit, TimeProvider time)
    : ICommandHandler<RequestAdvanceCommand, RequestAdvanceResultDto>
{
    public async Task<RequestAdvanceResultDto> Handle(RequestAdvanceCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var scope = user.ScopeFor(Perm.Advance.Request, Perm.Advance.RequestOwn);
        Guid householdId;
        if (scope == AccessScope.All)
            householdId = c.HouseholdId ?? throw new ApiException(ApiErrorCodes.BadRequest, "Hane seçilmelidir.");
        else
        {
            householdId = user.HouseholdId ?? throw new ApiException(ApiErrorCodes.Forbidden, "Bu işlem için yetkiniz yok.", StatusCodes.Status403Forbidden);
            if (c.HouseholdId is { } given && given != householdId)
                throw new ApiException(ApiErrorCodes.Forbidden, "Yalnızca kendi haneniz için avans talep edebilirsiniz.", StatusCodes.Status403Forbidden);
        }
        audit.OnBehalfOfHouseholdId = householdId;
        var now = time.GetUtcNow();
        var note = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim();

        if (c.ClientId is { } clientId)
        {
            // Aynı istemci UUID'siyle eşzamanlı tekrar: kilit sırası (AdvisoryLocks) gereği avans kilidi kullanılır (UUID uzayı avans kimlikleriyle çakışmaz);
            // ikinci istek kilidi bekler, ilkinin kaydını görür ve idempotent başarı döner (unique ihlali transaction'ı bozmaz).
            await AdvisoryLocks.Acquire(db, AdvisoryLocks.Advance(clientId), ct);
            var byClient = await db.AdvanceRequests.AsNoTracking().FirstOrDefaultAsync(r => r.ClientId == clientId, ct);
            if (byClient is not null)
            {
                if (byClient.HouseholdId != householdId || byClient.Amount != c.Amount)
                    throw new ApiException(ApiErrorCodes.ClientIdReused, "Bu istemci kimliği farklı bir avans talebi için kullanılmış; yeni bir kimlikle gönderin.", StatusCodes.Status409Conflict);
                return new RequestAdvanceResultDto((await AdvanceAccess.ToDtos(db, user, [byClient], now, ct))[0], true);
            }
        }

        var household = await db.Households.AsNoTracking().Where(h => h.Id == householdId).Select(h => new { h.Status }).FirstOrDefaultAsync(ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Hane bulunamadı.", StatusCodes.Status404NotFound);
        if (household.Status != HouseholdStatus.Active)
            throw new ApiException(ApiErrorCodes.Conflict, "Hane pasif; avans talebi açılamaz.", StatusCodes.Status409Conflict);

        var open = await db.AdvanceRequests.AsNoTracking().Where(r => r.HouseholdId == householdId && (r.Status == AdvanceStatus.Requested || r.Status == AdvanceStatus.Approved))
            .Select(r => new { r.Id }).FirstOrDefaultAsync(ct);
        if (open is not null)
            throw new ApiException(ApiErrorCodes.AdvanceOpenExists, "Hanenin zaten açık bir avans talebi var; önce o sonuçlanmalı ya da iptal edilmeli.", StatusCodes.Status409Conflict)
                { Extensions = new Dictionary<string, object?> { ["existingAdvanceId"] = open.Id } };

        var request = new AdvanceRequest
        {
            Id = Guid.CreateVersion7(), ClientId = c.ClientId, HouseholdId = householdId, Amount = c.Amount, Note = note,
            Status = AdvanceStatus.Requested, RequestedByUserId = me, RequestedAt = now,
        };
        db.AdvanceRequests.Add(request);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return new RequestAdvanceResultDto((await AdvanceAccess.ToDtos(db, user, [request], now, ct))[0], false);
    }
}

// ---- Onay ----
/// <summary>
/// Avansı onaylar (<c>Advance.Approve</c>). Onaylayan, talebi açan kişiyse ya da talep kendi hanesine aitse işlem "kendi talebini onayladı" olarak
/// işaretlenir (audit ve talep kaydı). Onayla birlikte son ödeme anı sabitlenir (varsayılan 7 gün; ayarlanabilir); süre içinde ödenmezse otomatik iptal olur.
/// Çiftçiye bildirim gider (kanal tercihine göre uygulama içi / SMS).
/// </summary>
[RequirePermission(Perm.Advance.Approve)]
public sealed record ApproveAdvanceCommand(Guid AdvanceId, string? Note) : ICommand<AdvanceRequestDto>;

internal sealed class ApproveAdvanceValidator : AbstractValidator<ApproveAdvanceCommand>
{
    public ApproveAdvanceValidator()
    {
        RuleFor(x => x.AdvanceId).NotEmpty();
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

internal sealed class ApproveAdvanceHandler(
    AppDbContext db, ICurrentUser user, IAuditContext audit, IHouseholdNotifier notifier, IOptions<AdvanceOptions> options, TimeProvider time)
    : ICommandHandler<ApproveAdvanceCommand, AdvanceRequestDto>
{
    public async Task<AdvanceRequestDto> Handle(ApproveAdvanceCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.AdvanceRequests.AsNoTracking().Where(r => r.Id == c.AdvanceId).Select(r => (Guid?)r.HouseholdId).FirstOrDefaultAsync(ct) ?? throw AdvanceAccess.NotFound();
        audit.OnBehalfOfHouseholdId = head;
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Advance(c.AdvanceId), ct);
        var request = await db.AdvanceRequests.FirstAsync(r => r.Id == c.AdvanceId, ct); // kilitten SONRA taze okuma
        if (!AdvanceRules.CanTransition(request.Status, AdvanceStatus.Approved)) throw AdvanceAccess.InvalidState("Onay", request.Status);
        if (await db.Households.AsNoTracking().Where(h => h.Id == request.HouseholdId).Select(h => h.Status).FirstAsync(ct) != HouseholdStatus.Active)
            throw new ApiException(ApiErrorCodes.Conflict, "Hane pasif; avans onaylanamaz.", StatusCodes.Status409Conflict);

        var now = time.GetUtcNow();
        var self = AdvanceRules.IsSelfApproval(me, request.RequestedByUserId, user.HouseholdId, request.HouseholdId);
        audit.IsSelfApproval = self;
        request.Status = AdvanceStatus.Approved;
        request.DecidedByUserId = me;
        request.DecidedAt = now;
        request.DecisionNote = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note.Trim();
        request.SelfApproved = self;
        request.ExpiresAt = AdvanceRules.ExpiresAt(now, await AdvanceAccess.ExpiryDays(db, options, ct));

        var (title, body, sms) = AdvanceNotificationText.Approved(request.Amount, request.ExpiresAt.Value);
        await notifier.Notify(request.HouseholdId, NotificationTypes.AdvanceApproved, title, body, sms, me, ct);
        await db.SaveChangesAsync(ct);
        return (await AdvanceAccess.ToDtos(db, user, [request], now, ct))[0];
    }
}

// ---- Red ----
/// <summary>Avansı reddeder (<c>Advance.Approve</c>); gerekçe zorunludur ve çiftçiye bildirilir.</summary>
[RequirePermission(Perm.Advance.Approve)]
public sealed record RejectAdvanceCommand(Guid AdvanceId, string Reason) : ICommand<AdvanceRequestDto>;

internal sealed class RejectAdvanceValidator : AbstractValidator<RejectAdvanceCommand>
{
    public RejectAdvanceValidator()
    {
        RuleFor(x => x.AdvanceId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Red gerekçesi zorunludur.").MinimumLength(3).MaximumLength(300);
    }
}

internal sealed class RejectAdvanceHandler(AppDbContext db, ICurrentUser user, IAuditContext audit, IHouseholdNotifier notifier, TimeProvider time)
    : ICommandHandler<RejectAdvanceCommand, AdvanceRequestDto>
{
    public async Task<AdvanceRequestDto> Handle(RejectAdvanceCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.AdvanceRequests.AsNoTracking().Where(r => r.Id == c.AdvanceId).Select(r => (Guid?)r.HouseholdId).FirstOrDefaultAsync(ct) ?? throw AdvanceAccess.NotFound();
        audit.OnBehalfOfHouseholdId = head;
        audit.Note = c.Reason.Trim();
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Advance(c.AdvanceId), ct);
        var request = await db.AdvanceRequests.FirstAsync(r => r.Id == c.AdvanceId, ct);
        if (!AdvanceRules.CanTransition(request.Status, AdvanceStatus.Rejected)) throw AdvanceAccess.InvalidState("Red", request.Status);

        var now = time.GetUtcNow();
        audit.IsSelfApproval = AdvanceRules.IsSelfApproval(me, request.RequestedByUserId, user.HouseholdId, request.HouseholdId); // kendi talebi üzerindeki karar da izlenir
        request.Status = AdvanceStatus.Rejected;
        request.DecidedByUserId = me;
        request.DecidedAt = now;
        request.DecisionNote = c.Reason.Trim();
        var (title, body, sms) = AdvanceNotificationText.Rejected(request.Amount, request.DecisionNote);
        await notifier.Notify(request.HouseholdId, NotificationTypes.AdvanceRejected, title, body, sms, me, ct);
        await db.SaveChangesAsync(ct);
        return (await AdvanceAccess.ToDtos(db, user, [request], now, ct))[0];
    }
}

// ---- İptal ----
/// <summary>
/// Talebi iptal eder. Talebi açan kişi ya da hanenin kendisi (<c>Advance.Request.Own</c>) beklemede/onaylı avansı iptal edebilir; onay yetkisi
/// olan (<c>Advance.Approve</c>) henüz ÖDENMEMİŞ onaylı avansı gerekçeyle (zorunlu) iptal edebilir ("kendi talebini onayladı" mantığıyla audit'e işaretlenir).
/// Ödenen avans iptal edilemez (yalnızca "ödemeyi geri al"). İptal çiftçinin kendisi dışında biri tarafından yapıldıysa çiftçiye bildirim gider.
/// </summary>
[RequirePermission(Perm.Advance.RequestOwn, Perm.Advance.Request, Perm.Advance.Approve)]
public sealed record CancelAdvanceCommand(Guid AdvanceId, string? Reason) : ICommand<AdvanceRequestDto>;

internal sealed class CancelAdvanceValidator : AbstractValidator<CancelAdvanceCommand>
{
    public CancelAdvanceValidator()
    {
        RuleFor(x => x.AdvanceId).NotEmpty();
        RuleFor(x => x.Reason).MaximumLength(300);
    }
}

internal sealed class CancelAdvanceHandler(AppDbContext db, ICurrentUser user, IAuditContext audit, IHouseholdNotifier notifier, TimeProvider time)
    : ICommandHandler<CancelAdvanceCommand, AdvanceRequestDto>
{
    public async Task<AdvanceRequestDto> Handle(CancelAdvanceCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.AdvanceRequests.AsNoTracking().Where(r => r.Id == c.AdvanceId).Select(r => (Guid?)r.HouseholdId).FirstOrDefaultAsync(ct) ?? throw AdvanceAccess.NotFound();
        AdvanceAccess.EnsureCanView(user, head); // başkasının talebi "yok" gibi
        audit.OnBehalfOfHouseholdId = head;
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Advance(c.AdvanceId), ct);
        var request = await db.AdvanceRequests.FirstAsync(r => r.Id == c.AdvanceId, ct);

        var ownHousehold = user.HasPermission(Perm.Advance.RequestOwn) && user.HouseholdId == request.HouseholdId;
        var decision = AdvanceRules.EvaluateCancel(request.Status, me, request.RequestedByUserId, ownHousehold, user.HasPermission(Perm.Advance.Approve));
        switch (decision)
        {
            case AdvanceCancelDecision.InvalidState: throw AdvanceAccess.InvalidState("İptal", request.Status);
            case AdvanceCancelDecision.NotAllowed:
                throw new ApiException(ApiErrorCodes.Forbidden, "Bu talebi yalnızca talebi açan kişi, hanenin kendisi ya da onay yetkisi olan (onaylı avansı) iptal edebilir.", StatusCodes.Status403Forbidden);
            case AdvanceCancelDecision.AllowedAsApprover:
                if (string.IsNullOrWhiteSpace(c.Reason) || c.Reason.Trim().Length < 3)
                    throw new ApiException(ApiErrorCodes.BadRequest, "Onaylanmış avansı iptal etmek için gerekçe (en az 3 karakter) zorunludur.", StatusCodes.Status400BadRequest);
                audit.Note = c.Reason.Trim();
                break;
        }
        // Onay yetkisi olan, kendi açtığı ya da kendi hanesine ait avansı iptal ediyorsa "kendi talebi üzerinde işlem" olarak işaretlenir (onayla aynı mantık).
        if (user.HasPermission(Perm.Advance.Approve))
            audit.IsSelfApproval = AdvanceRules.IsSelfApproval(me, request.RequestedByUserId, user.HouseholdId, request.HouseholdId);

        var now = time.GetUtcNow();
        request.Status = AdvanceStatus.Cancelled;
        request.CancelledByUserId = me;
        request.CancelledAt = now;
        request.CancelReason = string.IsNullOrWhiteSpace(c.Reason) ? null : c.Reason.Trim();
        // Çiftçinin kendisi iptal ettiyse bildirim gitmez; personel iptal ettiyse çiftçiye gider (hanenin aktif sorumlusu işlemi yapansa Notify atlar).
        var (title, body, sms) = AdvanceNotificationText.CancelledByStaff(request.Amount);
        await notifier.Notify(request.HouseholdId, NotificationTypes.AdvanceCancelled, title, body, sms, me, ct);
        await db.SaveChangesAsync(ct);
        return (await AdvanceAccess.ToDtos(db, user, [request], now, ct))[0];
    }
}

// ---- Ödeme (kasiyer) ----
/// <param name="CashDayId">Çıkışın yazıldığı kasa günü.</param>
/// <param name="ExpectedCashAfter">Ödemeden sonra kasa gününün beklenen nakdi.</param>
public sealed record PayAdvanceResultDto(AdvanceRequestDto Advance, Guid LedgerEntryId, Guid CashMovementId, Guid CashDayId, decimal ExpectedCashAfter, bool AlreadyExisted);

/// <summary>
/// Onaylanmış avansı kasadan öder (<c>Advance.Payout</c>). Yalnızca onaylı ve süresi dolmamış avans ödenir; açık kasa günü yoksa 409 <c>cash_day_not_open</c>,
/// açık gün bugüne ait değilse 409 <c>cash_day_stale</c> ("önce önceki kasa gününü kapatın"). Aynı transaction'da: kasa çıkış hareketi + cari hesap kaydı
/// (kategori Payout, ödeme şekli Nakit, kaynak Advance) + durum Paid. Çift ödeme ve ödeme/süre dolumu yarışı avans kilidiyle engellenir (ikinci istek 409
/// <c>advance_invalid_state</c>); aynı kasiyerin aynı <c>clientRequestId</c> ile tekrarı (yanıt kaybolduysa) mevcut sonucu döner.
/// </summary>
[RequirePermission(Perm.Advance.Payout)]
public sealed record PayAdvanceCommand(Guid AdvanceId, Guid? ClientRequestId) : ICommand<PayAdvanceResultDto>;

internal sealed class PayAdvanceValidator : AbstractValidator<PayAdvanceCommand>
{
    public PayAdvanceValidator() => RuleFor(x => x.AdvanceId).NotEmpty();
}

internal sealed class PayAdvanceHandler(AppDbContext db, ILedger ledger, IPeriodService periods, ICurrentUser user, IAuditContext audit, TimeProvider time)
    : ICommandHandler<PayAdvanceCommand, PayAdvanceResultDto>
{
    public async Task<PayAdvanceResultDto> Handle(PayAdvanceCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.AdvanceRequests.AsNoTracking().Where(r => r.Id == c.AdvanceId).Select(r => (Guid?)r.HouseholdId).FirstOrDefaultAsync(ct) ?? throw AdvanceAccess.NotFound();
        audit.OnBehalfOfHouseholdId = head;

        // Kilit sırası (AdvisoryLocks): avans (0a) -> dönem hazırlama (3) -> kasa (0b) -> defter anahtarı (6). Her şey tek transaction'da.
        var now = time.GetUtcNow();
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Advance(c.AdvanceId), ct);
        await periods.EnsureForDate(TurkeyTime.ToLocalDate(now), ct);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.CashDesk, ct);

        var request = await db.AdvanceRequests.FirstAsync(r => r.Id == c.AdvanceId, ct); // kilitlerden SONRA taze okuma

        // Yanıtı kaybolan isteğin aynı kasiyer + aynı istemci UUID'siyle tekrarı: mevcut sonucu döndür (ikinci ödeme yazılmaz).
        if (request.Status == AdvanceStatus.Paid && c.ClientRequestId is { } rid && request.PayClientId == rid && request.PaidByUserId == me)
        {
            var existing = await db.CashMovements.AsNoTracking().FirstAsync(m => m.AdvanceRequestId == request.Id && m.Type == CashMovementType.AdvancePayout, ct);
            var existingDay = await db.CashDays.AsNoTracking().FirstAsync(d => d.Id == existing.CashDayId, ct);
            var all = await db.CashMovements.AsNoTracking().Where(m => m.CashDayId == existingDay.Id).Select(m => new { m.Direction, m.Amount }).ToListAsync(ct);
            return new PayAdvanceResultDto((await AdvanceAccess.ToDtos(db, user, [request], now, ct))[0], request.LedgerEntryId!.Value, existing.Id, existingDay.Id,
                existingDay.ExpectedAmount ?? Modules.Cash.CashRules.Expected(existingDay.OpeningAmount, all.Select(m => (m.Direction, m.Amount))), true);
        }

        if (request.Status != AdvanceStatus.Approved) throw AdvanceAccess.InvalidState("Ödeme", request.Status);
        if (AdvanceRules.IsExpired(request.ExpiresAt!.Value, now))
            throw new ApiException(ApiErrorCodes.AdvanceExpired, "Bu avansın ödeme süresi doldu; yeniden talep edilmelidir.", StatusCodes.Status409Conflict);
        if (await db.Households.AsNoTracking().Where(h => h.Id == request.HouseholdId).Select(h => h.Status).FirstAsync(ct) != HouseholdStatus.Active)
            throw new ApiException(ApiErrorCodes.Conflict, "Hane pasif; avans ödenemez.", StatusCodes.Status409Conflict);
        var day = await db.CashDays.FirstOrDefaultAsync(d => d.Status == CashDayStatus.Open, ct)
            ?? throw new ApiException(ApiErrorCodes.CashDayNotOpen, "Açık kasa günü yok; avans ödemesi için önce kasa gününü açın.", StatusCodes.Status409Conflict);
        if (Modules.Cash.CashRules.IsStale(day.BusinessDate, TurkeyTime.ToLocalDate(now)))
            throw new ApiException(ApiErrorCodes.CashDayStale, "Açık kasa günü bugüne ait değil; önce önceki kasa gününü kapatıp bugünü açın.", StatusCodes.Status409Conflict);
        // Kasa yeterliliği (elle çıkışla aynı kural, aynı kasa kilidi altında): beklenen nakit avans tutarından azsa ödenmez; önce kasaya giriş yapılır.
        var current = await db.CashMovements.AsNoTracking().Where(m => m.CashDayId == day.Id).Select(m => new { m.Direction, m.Amount }).ToListAsync(ct);
        var expectedBefore = Modules.Cash.CashRules.Expected(day.OpeningAmount, current.Select(m => (m.Direction, m.Amount)));
        if (!Modules.Cash.CashRules.CanPayOut(expectedBefore, request.Amount))
            throw new ApiException(ApiErrorCodes.CashInsufficient,
                $"Kasadaki beklenen nakit ({expectedBefore:N2} TL) avans tutarından ({request.Amount:N2} TL) az; önce kasaya giriş hareketi yapın.", StatusCodes.Status409Conflict);

        var entry = await ledger.Append(new LedgerAppendRequest(request.HouseholdId, LedgerDirection.Debit, LedgerCategory.Payout, request.Amount,
            LedgerSources.Advance, request.Id, 0, null, null, null, "Avans ödemesi", now, LedgerPaymentMethod.Cash), ct);

        var movement = new CashMovement
        {
            Id = Guid.CreateVersion7(), CashDayId = day.Id, Type = CashMovementType.AdvancePayout, Direction = CashDirection.Out, Amount = request.Amount,
            AdvanceRequestId = request.Id, CreatedByUserId = me, CreatedAt = now,
        };
        db.CashMovements.Add(movement);
        request.Status = AdvanceStatus.Paid;
        request.PaidByUserId = me;
        request.PaidAt = now;
        request.PayClientId = c.ClientRequestId;
        request.LedgerEntryId = entry.EntryId;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }

        var movements = await db.CashMovements.AsNoTracking().Where(m => m.CashDayId == day.Id).Select(m => new { m.Direction, m.Amount }).ToListAsync(ct);
        var expected = Modules.Cash.CashRules.Expected(day.OpeningAmount, movements.Select(m => (m.Direction, m.Amount)));
        return new PayAdvanceResultDto((await AdvanceAccess.ToDtos(db, user, [request], now, ct))[0], entry.EntryId, movement.Id, day.Id, expected, false);
    }
}

// ---- Ödemeyi geri alma ----
public sealed record ReverseAdvancePaymentResultDto(AdvanceRequestDto Advance, Guid ReversalEntryId, Guid CashMovementId, Guid CashDayId, decimal ExpectedCashAfter);

/// <summary>
/// Ödenmiş avansın ödemesini geri alır (<c>Ledger.Entry.Reverse</c>: muhasebe; cari düzeltme izni, yeni izin açılmadı). Aynı transaction'da: ters cari kayıt
/// (veresiye iptaliyle aynı dönem kuralı) + kasaya GİRİŞ hareketi (açık ve bugüne ait kasa günü gerekir) + avans durumu Reversed. Gerekçe zorunludur ve
/// yalnızca personele görünür. Çift geri alma avans kilidiyle engellenir. Genel ters kayıt avans kayıtlarına uygulanmaz (409).
/// </summary>
[RequirePermission(Perm.Ledger.EntryReverse)]
public sealed record ReverseAdvancePaymentCommand(Guid AdvanceId, string Reason) : ICommand<ReverseAdvancePaymentResultDto>;

internal sealed class ReverseAdvancePaymentValidator : AbstractValidator<ReverseAdvancePaymentCommand>
{
    public ReverseAdvancePaymentValidator()
    {
        RuleFor(x => x.AdvanceId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(3).MaximumLength(300).WithName("Gerekçe");
    }
}

internal sealed class ReverseAdvancePaymentHandler(AppDbContext db, ILedger ledger, IPeriodService periods, ICurrentUser user, IAuditContext audit, TimeProvider time)
    : ICommandHandler<ReverseAdvancePaymentCommand, ReverseAdvancePaymentResultDto>
{
    public async Task<ReverseAdvancePaymentResultDto> Handle(ReverseAdvancePaymentCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.AdvanceRequests.AsNoTracking().Where(r => r.Id == c.AdvanceId).Select(r => (Guid?)r.HouseholdId).FirstOrDefaultAsync(ct) ?? throw AdvanceAccess.NotFound();
        audit.OnBehalfOfHouseholdId = head;
        audit.Note = c.Reason.Trim();

        var now = time.GetUtcNow();
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Advance(c.AdvanceId), ct);
        await periods.EnsureForDate(TurkeyTime.ToLocalDate(now), ct);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.CashDesk, ct);

        var request = await db.AdvanceRequests.FirstAsync(r => r.Id == c.AdvanceId, ct); // kilitlerden SONRA taze okuma
        if (!AdvanceRules.CanTransition(request.Status, AdvanceStatus.Reversed)) throw AdvanceAccess.InvalidState("Ödemeyi geri alma", request.Status);
        var day = await db.CashDays.FirstOrDefaultAsync(d => d.Status == CashDayStatus.Open, ct)
            ?? throw new ApiException(ApiErrorCodes.CashDayNotOpen, "Açık kasa günü yok; ödemeyi geri almak için önce kasa gününü açın.", StatusCodes.Status409Conflict);
        if (Modules.Cash.CashRules.IsStale(day.BusinessDate, TurkeyTime.ToLocalDate(now)))
            throw new ApiException(ApiErrorCodes.CashDayStale, "Açık kasa günü bugüne ait değil; önce önceki kasa gününü kapatıp bugünü açın.", StatusCodes.Status409Conflict);

        var reason = c.Reason.Trim();
        var reversal = await LedgerReversal.ReverseFollowingPeriodRule(db, ledger, request.LedgerEntryId!.Value, $"Avans ödemesi geri alma: {reason}", ct);
        var movement = new CashMovement
        {
            Id = Guid.CreateVersion7(), CashDayId = day.Id, Type = CashMovementType.AdvanceReversal, Direction = CashDirection.In, Amount = request.Amount,
            Description = "Avans ödemesi geri alındı", AdvanceRequestId = request.Id, CreatedByUserId = me, CreatedAt = now,
        };
        db.CashMovements.Add(movement);
        request.Status = AdvanceStatus.Reversed;
        request.ReversedByUserId = me;
        request.ReversedAt = now;
        request.ReverseReason = reason;
        request.ReversalEntryId = reversal.EntryId;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }

        var movements = await db.CashMovements.AsNoTracking().Where(m => m.CashDayId == day.Id).Select(m => new { m.Direction, m.Amount }).ToListAsync(ct);
        var expected = Modules.Cash.CashRules.Expected(day.OpeningAmount, movements.Select(m => (m.Direction, m.Amount)));
        return new ReverseAdvancePaymentResultDto((await AdvanceAccess.ToDtos(db, user, [request], now, ct))[0], reversal.EntryId, movement.Id, day.Id, expected);
    }
}

// ---- Liste ve ayrıntı ----
/// <summary>
/// Avans talepleri. Personel (talep/onay/ödeme/cari görme yetkisi) tüm talepleri durum, hane, tarih ve "kendi talebini onayladı" süzgeçleriyle görür;
/// çiftçi yalnızca kendi hanesinin taleplerini görür. En yeni önce.
/// </summary>
/// <param name="OpenOnly">Yalnızca beklemede ve onaylı talepler.</param>
/// <param name="SelfApprovedOnly">Yalnızca "kendi talebini onayladı" işaretli talepler (personel).</param>
[RequirePermission(Perm.Advance.RequestOwn, Perm.Advance.Request, Perm.Advance.Approve, Perm.Advance.Payout, Perm.Ledger.View)]
public sealed record ListAdvanceRequestsQuery(
    AdvanceStatus? Status, bool? OpenOnly, Guid? HouseholdId, bool? SelfApprovedOnly, DateOnly? From, DateOnly? To, int Page = 1, int PageSize = 50) : IQuery<PagedResult<AdvanceRequestDto>>;

internal sealed class ListAdvanceRequestsHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : IQueryHandler<ListAdvanceRequestsQuery, PagedResult<AdvanceRequestDto>>
{
    public async Task<PagedResult<AdvanceRequestDto>> Handle(ListAdvanceRequestsQuery q, CancellationToken ct)
    {
        var query = db.AdvanceRequests.AsNoTracking().AsQueryable();
        if (AdvanceAccess.IsStaff(user))
        {
            if (q.HouseholdId is { } h) query = query.Where(r => r.HouseholdId == h);
            if (q.SelfApprovedOnly == true) query = query.Where(r => r.SelfApproved);
        }
        else
        {
            var own = user.HouseholdId ?? throw new ApiException(ApiErrorCodes.Forbidden, "Bu işlem için yetkiniz yok.", StatusCodes.Status403Forbidden);
            query = query.Where(r => r.HouseholdId == own);
        }
        if (q.Status is { } s) query = query.Where(r => r.Status == s);
        if (q.OpenOnly == true) query = query.Where(r => r.Status == AdvanceStatus.Requested || r.Status == AdvanceStatus.Approved);
        if (q.From is { } from) { var start = TurkeyTime.StartOfDay(from); query = query.Where(r => r.RequestedAt >= start); }
        if (q.To is { } to) { var end = TurkeyTime.StartOfDay(to.AddDays(1)); query = query.Where(r => r.RequestedAt < end); }

        var page = Paging.NormalizePage(q.Page);
        var size = Paging.NormalizePageSize(q.PageSize);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(r => r.RequestedAt).ThenByDescending(r => r.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<AdvanceRequestDto>(await AdvanceAccess.ToDtos(db, user, rows, time.GetUtcNow(), ct), page, size, total);
    }
}

/// <summary>
/// Avans talebi ayrıntısı. Onaylama ya da cari hesabı görme yetkisi olana karar bağlamı da döner: hanenin güncel dönemdeki bakiyesi ve dönemin süt alacağı.
/// </summary>
[RequirePermission(Perm.Advance.RequestOwn, Perm.Advance.Request, Perm.Advance.Approve, Perm.Advance.Payout, Perm.Ledger.View)]
public sealed record GetAdvanceRequestQuery(Guid AdvanceId) : IQuery<AdvanceDetailDto>;

internal sealed class GetAdvanceRequestHandler(AppDbContext db, ICurrentUser user, IPeriodService periods, TimeProvider time) : IQueryHandler<GetAdvanceRequestQuery, AdvanceDetailDto>
{
    public async Task<AdvanceDetailDto> Handle(GetAdvanceRequestQuery q, CancellationToken ct)
    {
        var request = await db.AdvanceRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == q.AdvanceId, ct) ?? throw AdvanceAccess.NotFound();
        AdvanceAccess.EnsureCanView(user, request.HouseholdId);
        var now = time.GetUtcNow();
        var dto = (await AdvanceAccess.ToDtos(db, user, [request], now, ct))[0];
        var context = AdvanceAccess.CanSeeContext(user) ? await AdvanceAccess.LoadContext(db, periods, request.HouseholdId, now, ct) : null;
        return new AdvanceDetailDto(dto, context);
    }
}

// ---- Ayar: onaylı avansın geçerlilik süresi ----
public sealed record AdvanceSettingsDto(int ExpiryDays, bool IsDefault, DateTimeOffset? UpdatedAt);

/// <summary>Avans geçerlilik süresi ayarı: ödemeyi yapanlar, onaylayanlar ve ayarı yönetenler görür.</summary>
[RequirePermission(Perm.Advance.Approve, Perm.Advance.Payout, Perm.Settlement.PeriodSettingsManage)]
public sealed record GetAdvanceSettingsQuery : IQuery<AdvanceSettingsDto>;

internal sealed class GetAdvanceSettingsHandler(AppDbContext db, IOptions<AdvanceOptions> options) : IQueryHandler<GetAdvanceSettingsQuery, AdvanceSettingsDto>
{
    public async Task<AdvanceSettingsDto> Handle(GetAdvanceSettingsQuery q, CancellationToken ct)
    {
        var stored = await db.AdvanceSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        return new AdvanceSettingsDto(await AdvanceAccess.ExpiryDays(db, options, ct), stored is null, stored?.UpdatedAt);
    }
}

/// <summary>
/// Onaylanan avansın ödeme için geçerlilik süresini (gün, 1-60) belirler. Mevcut dönem başlangıç günü ayarının iznini kullanır
/// (<c>Settlement.PeriodSettings.Manage</c>, yönetim kurulu). Yalnızca bundan sonra onaylanan avansları etkiler (onaylı avansın son günü sabitlenmiştir).
/// </summary>
[RequirePermission(Perm.Settlement.PeriodSettingsManage)]
public sealed record SetAdvanceExpiryDaysCommand(int ExpiryDays) : ICommand<AdvanceSettingsDto>;

internal sealed class SetAdvanceExpiryDaysValidator : AbstractValidator<SetAdvanceExpiryDaysCommand>
{
    public SetAdvanceExpiryDaysValidator() =>
        RuleFor(x => x.ExpiryDays).InclusiveBetween(AdvanceRules.MinExpiryDays, AdvanceRules.MaxExpiryDays).WithMessage("Geçerlilik süresi 1 ile 60 gün arasında olmalı.");
}

internal sealed class SetAdvanceExpiryDaysHandler(AppDbContext db, ICurrentUser user, TimeProvider time) : ICommandHandler<SetAdvanceExpiryDaysCommand, AdvanceSettingsDto>
{
    public async Task<AdvanceSettingsDto> Handle(SetAdvanceExpiryDaysCommand c, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var settings = await db.AdvanceSettings.FirstOrDefaultAsync(ct);
        if (settings is null) db.AdvanceSettings.Add(new AdvanceSettings { ExpiryDays = c.ExpiryDays, UpdatedAt = now, UpdatedByUserId = user.UserId });
        else { settings.ExpiryDays = c.ExpiryDays; settings.UpdatedAt = now; settings.UpdatedByUserId = user.UserId; }
        await db.SaveChangesAsync(ct);
        return new AdvanceSettingsDto(c.ExpiryDays, false, now);
    }
}
