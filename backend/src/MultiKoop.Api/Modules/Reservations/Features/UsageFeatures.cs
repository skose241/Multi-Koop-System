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
using MultiKoop.Api.Modules.Ledger.Domain;
using MultiKoop.Api.Modules.Ledger.Services;
using MultiKoop.Api.Modules.Prices.Services;
using MultiKoop.Api.Modules.Reservations.Domain;

namespace MultiKoop.Api.Modules.Reservations.Features;

/// <summary>Tamamlama / düzeltme ortak yardımcıları: fiyat, tutar, defter satırı.</summary>
internal static class ReservationCharging
{
    public static string SourceOf(ResourceKind kind) => kind == ResourceKind.Well ? LedgerSources.Water : LedgerSources.Machine;

    /// <summary>Kullanım gününde (Türkiye günü, gerçek başlangıç) geçerli saat ücreti; yoksa 409 <c>price_not_defined</c>.</summary>
    public static async Task<decimal> PriceFor(AppDbContext db, IPriceCatalog prices, Guid priceItemId, DateTimeOffset actualStart, CancellationToken ct) =>
        await FindPrice(db, prices, priceItemId, actualStart, ct)
            ?? throw new ApiException(ApiErrorCodes.PriceNotDefined, "Bu kaynağın saat ücreti kullanım gününde tanımlı değil; muhasebe fiyatı girmeden kullanım kaydedilemez.", StatusCodes.Status409Conflict);

    /// <summary>Verilen anın Türkiye gününde geçerli saat ücreti; yoksa null.</summary>
    public static async Task<decimal?> FindPrice(AppDbContext db, IPriceCatalog prices, Guid priceItemId, DateTimeOffset at, CancellationToken ct)
    {
        var code = await db.PriceItems.AsNoTracking().Where(i => i.Id == priceItemId).Select(i => i.Code).FirstAsync(ct);
        return await prices.GetPriceAt(code, TurkeyTime.StartOfDay(TurkeyTime.ToLocalDate(at)), ct);
    }

    public static string Describe(string resourceName, DateTimeOffset actualStart, decimal hours, bool corrected, bool late) =>
        $"{resourceName} kullanımı {TurkeyTime.ToLocal(actualStart):dd.MM.yyyy HH:mm} ({hours:0.##} saat){(corrected ? " (düzeltilmiş)" : "")}"
        + (late ? $" - geç girilen kullanım (kullanım tarihi {TurkeyTime.ToLocal(actualStart):dd.MM.yyyy}; o günün dönemi kapalı olduğu için açık döneme yazıldı)" : "");

    /// <summary>
    /// Borcun yazılacağı dönemi belirler. Kullanım gününün dönemi AÇIKSA normal (iş zamanı = gerçek başlangıç, o dönem). KAPALIYSA (ya da gün ilk dönemden önceyse) kullanıcı kararı gereği
    /// borç ŞİMDİKİ açık döneme "geç girilen kullanım" olarak yazılır (iş zamanı = şimdi); gerçek başlangıç ve o günün fiyatı kayıtta korunur. Defterin kapalı dönem koruması gevşemez:
    /// defter yalnızca açık dönem iş zamanı görür. Dönem oluşturma kilidi (AdvisoryLocks 3) defter kilitlerinden ÖNCE burada alınır.
    /// </summary>
    public static async Task<(bool Late, DateTimeOffset OccurredAt)> ResolveBooking(AppDbContext db, IPeriodService periods, DateTimeOffset actualStart, DateTimeOffset now, CancellationToken ct)
    {
        var day = TurkeyTime.ToLocalDate(actualStart);
        var found = await periods.FindForDate(day, ct);
        var late = found is not null
            ? found.Status != PeriodStatus.Open
            : await db.SettlementPeriods.AnyAsync(ct) && day < await db.SettlementPeriods.MinAsync(p => p.StartDate, ct);
        if (!late)
        {
            await periods.EnsureForDate(day, ct);
            return (false, actualStart);
        }
        await periods.EnsureForDate(TurkeyTime.ToLocalDate(now), ct);
        return (true, now);
    }

    /// <summary>Tutar sıfırdan büyükse cari borç (ModuleCharge, saat) yazar; ücret 0 ise defter kaydı yazılmaz (null).</summary>
    public static async Task<Guid?> AppendCharge(ILedger ledger, Reservation r, string resourceName, decimal hours, decimal unitPrice, DateTimeOffset actualStart, DateTimeOffset occurredAt, bool late, int revision, bool corrected, CancellationToken ct)
    {
        if (Money.LineAmount(hours, unitPrice) <= 0m) return null;
        var entry = await ledger.Append(LedgerAppendRequest.ForQuantity(r.HouseholdId, LedgerDirection.Debit, LedgerCategory.ModuleCharge, LedgerUnit.Hour, hours, unitPrice,
            SourceOf(r.Kind), r.Id, revision, Describe(resourceName, actualStart, hours, corrected, late), occurredAt), ct);
        return entry.EntryId;
    }
}

// ---- Tamamlama (gerçek kullanım) ----
/// <summary>
/// Onaylı rezervasyonun gerçek kullanımını girer (<c>Water.Approve</c> / <c>Machine.Approve</c>): gerçek başlangıç (yarım saat adımı) + süre (saat). Rezervasyon başlamadan ve bitişi gelecekte
/// kalacak biçimde girilemez. Aynı transaction'da cari hesaba borç yazılır (kesinti; birim saat, miktar, kullanım gününde geçerli saat ücreti snapshot'ı; işlem zamanı = gerçek başlangıç).
/// Gerçek süre rezervasyondan uzun olabilir ve başka bir rezervasyonla çakışması engel değildir. Fiyat yoksa 409 <c>price_not_defined</c>. Kullanım gününün dönemi kapandıysa borç şimdiki
/// açık döneme "geç girilen kullanım" olarak yazılır (gerçek tarih ve o günün fiyatı korunur; <c>lateEntered</c>).
/// </summary>
[RequirePermission(Perm.Water.Approve, Perm.Machine.Approve)]
public sealed record CompleteReservationCommand(Guid ReservationId, DateTimeOffset ActualStartAt, decimal ActualHours) : ICommand<ReservationDto>;

internal sealed class CompleteReservationValidator : AbstractValidator<CompleteReservationCommand>
{
    public CompleteReservationValidator() => RuleFor(x => x.ReservationId).NotEmpty();
}

internal sealed class CompleteReservationHandler(
    AppDbContext db, ILedger ledger, IPeriodService periods, IPriceCatalog prices, ICurrentUser user, IAuditContext audit, IOptions<ReservationOptions> options, TimeProvider time)
    : ICommandHandler<CompleteReservationCommand, ReservationDto>
{
    public async Task<ReservationDto> Handle(CompleteReservationCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.Reservations.AsNoTracking().Where(r => r.Id == c.ReservationId).Select(r => new { r.HouseholdId, r.Kind }).FirstOrDefaultAsync(ct) ?? throw ReservationAccess.NotFound();
        if (!ReservationAccess.CanApprove(user, head.Kind)) throw ReservationAccess.Forbidden("Bu türdeki kullanım saatini girme yetkiniz yok.");
        audit.OnBehalfOfHouseholdId = head.HouseholdId;

        // Kilit sırası (AdvisoryLocks): rezervasyon (0c) -> dönem hazırlama (3, defter içinde) -> defter anahtarı (6).
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Reservation(c.ReservationId), ct);
        var r = await db.Reservations.FirstAsync(x => x.Id == c.ReservationId, ct); // kilitten SONRA taze okuma (çift tamamlama yarışı)
        if (r.Status != ReservationStatus.Approved) throw ReservationAccess.InvalidState("Kullanım girişi", r.Status);
        var now = time.GetUtcNow();
        var actualStart = c.ActualStartAt.ToUniversalTime();
        if (ReservationRules.ValidateActual(r.StartAt, r.EndAt, actualStart, c.ActualHours, now) is { } error) throw ReservationAccess.ToException(error);

        var resource = await db.ReservationResources.AsNoTracking().FirstAsync(x => x.Id == r.ResourceId, ct);
        var price = await ReservationCharging.PriceFor(db, prices, resource.PriceItemId, actualStart, ct);
        var amount = Money.LineAmount(c.ActualHours, price);
        var (late, occurredAt) = await ReservationCharging.ResolveBooking(db, periods, actualStart, now, ct);
        var ledgerId = await ReservationCharging.AppendCharge(ledger, r, resource.Name, c.ActualHours, price, actualStart, occurredAt, late, 0, false, ct);
        r.LateEntered = late && ledgerId is not null;

        audit.IsSelfApproval = ReservationRules.IsSelfApproval(me, r.RequestedByUserId, user.HouseholdId, r.HouseholdId);
        r.Status = ReservationStatus.Completed;
        r.ActualStartAt = actualStart;
        r.ActualHours = c.ActualHours;
        r.CompletedByUserId = me;
        r.CompletedAt = now;
        r.UnitPrice = price;
        r.ChargeAmount = amount;
        r.LedgerEntryId = ledgerId;
        r.LedgerRevision = 0;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return (await ReservationAccess.ToDtos(db, user, [r], await ReservationAccess.LoadSettings(db, options, ct), now, ct))[0];
    }
}

// ---- Kullanılmadı ----
/// <summary>
/// "Kullanılmadı" işaretler (<c>Water.Approve</c> / <c>Machine.Approve</c>): yalnızca rezervasyon başladıktan sonra; borç yazmaz. Tamamlanmış (borç yazılmış) kayıt geri alınarak
/// "kullanılmadı"ya çevrilebilir: ters cari kayıt yazılır, gerekçe zorunludur ve düzeltme geçmişine eski değerlerle girer (orijinal dönem açıksa ters kayıt o döneme, kapalıysa güncel döneme).
/// </summary>
[RequirePermission(Perm.Water.Approve, Perm.Machine.Approve)]
public sealed record MarkReservationNotUsedCommand(Guid ReservationId, string? Reason) : ICommand<ReservationDto>;

internal sealed class MarkReservationNotUsedValidator : AbstractValidator<MarkReservationNotUsedCommand>
{
    public MarkReservationNotUsedValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
        RuleFor(x => x.Reason).MaximumLength(300);
    }
}

internal sealed class MarkReservationNotUsedHandler(
    AppDbContext db, ILedger ledger, IPeriodService periods, ICurrentUser user, IAuditContext audit, IOptions<ReservationOptions> options, TimeProvider time)
    : ICommandHandler<MarkReservationNotUsedCommand, ReservationDto>
{
    public async Task<ReservationDto> Handle(MarkReservationNotUsedCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.Reservations.AsNoTracking().Where(r => r.Id == c.ReservationId).Select(r => new { r.HouseholdId, r.Kind }).FirstOrDefaultAsync(ct) ?? throw ReservationAccess.NotFound();
        if (!ReservationAccess.CanApprove(user, head.Kind)) throw ReservationAccess.Forbidden("Bu türdeki rezervasyonları işaretleme yetkiniz yok.");
        audit.OnBehalfOfHouseholdId = head.HouseholdId;
        var reason = ReservationText.Clean(c.Reason);
        if (reason is not null) audit.Note = reason;

        var now = time.GetUtcNow();
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Reservation(c.ReservationId), ct);
        var r = await db.Reservations.FirstAsync(x => x.Id == c.ReservationId, ct);
        if (!ReservationRules.CanTransition(r.Status, ReservationStatus.NotUsed)) throw ReservationAccess.InvalidState("Kullanılmadı işareti", r.Status);
        audit.IsSelfApproval = ReservationRules.IsSelfApproval(me, r.RequestedByUserId, user.HouseholdId, r.HouseholdId);

        if (r.Status == ReservationStatus.Approved)
        {
            if (!ReservationRules.CanMarkNotUsed(r.StartAt, now))
                throw new ApiException(ApiErrorCodes.ReservationNotStarted, "Rezervasyon henüz başlamadı; kullanılmadı olarak işaretlenemez (gerekirse iptal edin).", StatusCodes.Status409Conflict);
        }
        else
        {
            // Completed -> NotUsed: gerekçeli geri alma; kullanım borcu ters kayıtla düzeltilir.
            if (!ReservationText.ValidReason(reason)) throw new ApiException(ApiErrorCodes.BadRequest, "Tamamlanmış kaydı geri almak için gerekçe (en az 3 karakter) zorunludur.");
            await periods.EnsureForDate(TurkeyTime.ToLocalDate(now), ct); // dönem hazırlama, defter kilitlerinden ÖNCE (sabit kilit sırası)
            Guid? reversalId = null;
            if (r.LedgerEntryId is { } entryId)
                reversalId = (await LedgerReversal.ReverseFollowingPeriodRule(db, ledger, entryId, $"Kullanılmadı olarak geri alındı: {reason}", ct)).EntryId;
            db.ReservationCorrections.Add(new ReservationCorrection
            {
                Id = Guid.CreateVersion7(), ReservationId = r.Id, Revision = r.CorrectionCount + 1, OldStatus = ReservationStatus.Completed, NewStatus = ReservationStatus.NotUsed,
                OldActualStartAt = r.ActualStartAt, OldActualHours = r.ActualHours, OldChargeAmount = r.ChargeAmount, Reason = reason!, CorrectedByUserId = me, CorrectedAt = now,
            });
            r.CorrectionCount++;
            r.ReversalEntryId = reversalId;
            r.ChargeAmount = 0m;
        }
        r.Status = ReservationStatus.NotUsed;
        r.NotUsedByUserId = me;
        r.NotUsedAt = now;
        r.NotUsedReason = reason;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return (await ReservationAccess.ToDtos(db, user, [r], await ReservationAccess.LoadSettings(db, options, ct), now, ct))[0];
    }
}

// ---- Düzeltme ----
/// <summary>
/// Tamamlanmış kaydın gerçek başlangıç/süresini düzeltir (<c>Water.Approve</c> / <c>Machine.Approve</c>); gerekçe zorunludur. Eski cari kayıt ters kayıtla kapatılır: orijinal dönem AÇIKSA o döneme,
/// KAPALIYSA güncel açık döneme (veresiye iptali ile aynı kural). Yeni değerle yeni kayıt (revizyon+1) yazılır; yeni kullanım gününün dönemi kapalıysa o da açık döneme "geç girilen kullanım"
/// olarak yazılır. Eski değerler ve düzelten kişi düzeltme geçmişinde kalır.
/// Fiyat: gün değişmediyse ilk kaydın fiyatı korunur, gün değiştiyse yeni günün fiyatı alınır.
/// </summary>
[RequirePermission(Perm.Water.Approve, Perm.Machine.Approve)]
public sealed record CorrectReservationUsageCommand(Guid ReservationId, DateTimeOffset ActualStartAt, decimal ActualHours, string Reason) : ICommand<ReservationDto>;

internal sealed class CorrectReservationUsageValidator : AbstractValidator<CorrectReservationUsageCommand>
{
    public CorrectReservationUsageValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Düzeltme gerekçesi zorunludur.").MinimumLength(3).MaximumLength(300);
    }
}

internal sealed class CorrectReservationUsageHandler(
    AppDbContext db, ILedger ledger, IPeriodService periods, IPriceCatalog prices, ICurrentUser user, IAuditContext audit, IOptions<ReservationOptions> options, TimeProvider time)
    : ICommandHandler<CorrectReservationUsageCommand, ReservationDto>
{
    public async Task<ReservationDto> Handle(CorrectReservationUsageCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.Reservations.AsNoTracking().Where(r => r.Id == c.ReservationId).Select(r => new { r.HouseholdId, r.Kind }).FirstOrDefaultAsync(ct) ?? throw ReservationAccess.NotFound();
        if (!ReservationAccess.CanApprove(user, head.Kind)) throw ReservationAccess.Forbidden("Bu türdeki kullanım kaydını düzeltme yetkiniz yok.");
        audit.OnBehalfOfHouseholdId = head.HouseholdId;
        audit.Note = c.Reason.Trim();

        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Reservation(c.ReservationId), ct);
        var r = await db.Reservations.FirstAsync(x => x.Id == c.ReservationId, ct); // kilitten SONRA taze okuma (çift düzeltme yarışı)
        if (r.Status != ReservationStatus.Completed) throw ReservationAccess.InvalidState("Kullanım düzeltmesi", r.Status);
        var now = time.GetUtcNow();
        var newStart = c.ActualStartAt.ToUniversalTime();
        if (newStart == r.ActualStartAt && c.ActualHours == r.ActualHours) throw new ApiException(ApiErrorCodes.BadRequest, "Yeni değerler mevcut değerlerle aynı; düzeltme gerekmiyor.");
        if (ReservationRules.ValidateActual(r.StartAt, r.EndAt, newStart, c.ActualHours, now) is { } error) throw ReservationAccess.ToException(error);
        audit.IsSelfApproval = ReservationRules.IsSelfApproval(me, r.RequestedByUserId, user.HouseholdId, r.HouseholdId);

        var resource = await db.ReservationResources.AsNoTracking().FirstAsync(x => x.Id == r.ResourceId, ct);
        var sameDay = TurkeyTime.ToLocalDate(newStart) == TurkeyTime.ToLocalDate(r.ActualStartAt!.Value);
        var price = sameDay ? r.UnitPrice!.Value : await ReservationCharging.PriceFor(db, prices, resource.PriceItemId, newStart, ct);
        var newAmount = Money.LineAmount(c.ActualHours, price);

        // Kilit sırası: dönem hazırlama (yeni kullanım günü ve şimdiki dönem; oluşturma kilidi) defter kilitlerinden ÖNCE.
        var (late, occurredAt) = await ReservationCharging.ResolveBooking(db, periods, newStart, now, ct);
        await periods.EnsureForDate(TurkeyTime.ToLocalDate(now), ct);
        if (r.LedgerEntryId is { } oldEntry)
            await LedgerReversal.ReverseFollowingPeriodRule(db, ledger, oldEntry, $"Kullanım düzeltmesi ({r.ActualHours:0.##} saat → {c.ActualHours:0.##} saat): {c.Reason.Trim()}", ct);
        var revision = r.LedgerRevision + 1;
        var newEntry = await ReservationCharging.AppendCharge(ledger, r, resource.Name, c.ActualHours, price, newStart, occurredAt, late, revision, true, ct);
        r.LateEntered = late && newEntry is not null;

        db.ReservationCorrections.Add(new ReservationCorrection
        {
            Id = Guid.CreateVersion7(), ReservationId = r.Id, Revision = r.CorrectionCount + 1, OldStatus = ReservationStatus.Completed, NewStatus = ReservationStatus.Completed,
            OldActualStartAt = r.ActualStartAt, OldActualHours = r.ActualHours, OldChargeAmount = r.ChargeAmount,
            NewActualStartAt = newStart, NewActualHours = c.ActualHours, NewChargeAmount = newAmount, Reason = c.Reason.Trim(), CorrectedByUserId = me, CorrectedAt = now,
        });
        r.CorrectionCount++;
        r.ActualStartAt = newStart;
        r.ActualHours = c.ActualHours;
        r.UnitPrice = price;
        r.ChargeAmount = newAmount;
        r.LedgerEntryId = newEntry;
        r.LedgerRevision = revision;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return (await ReservationAccess.ToDtos(db, user, [r], await ReservationAccess.LoadSettings(db, options, ct), now, ct))[0];
    }
}
