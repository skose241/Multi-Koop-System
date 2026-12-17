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
using MultiKoop.Api.Modules.Notifications;
using MultiKoop.Api.Modules.Prices.Services;
using MultiKoop.Api.Modules.Reservations.Domain;

namespace MultiKoop.Api.Modules.Reservations.Features;

internal static class ReservationText
{
    public static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    public static bool ValidReason(string? s) => !string.IsNullOrWhiteSpace(s) && s.Trim().Length is >= 3 and <= 300;
}

// ---- Talep ----
/// <summary>
/// Rezervasyon talebi açar. <b>Çiftçi yolu</b>: <c>householdId</c> verilmez, kendi hanesi için (<c>Water.Request.Own</c>/<c>Machine.Request.Own</c>); üst sınır ve ara süresi aşılamaz
/// (personel izni olsa bile hane verilmeden açılan talep bu yoldur). <b>Personel yolu</b>: <c>householdId</c> verilir (<c>Water.Request</c>/<c>Machine.Request</c>), herhangi bir aktif hane adına;
/// üst sınır / ara süresi yalnızca <c>overrideReason</c> (gerekçe) yazılarak aşılır, kayıt "sınır aşıldı" olarak işaretlenir (kendi hanesi için ise ayrıca "kendi talebi"). Çakışma asla aşılamaz.
/// Saatler Türkiye saatine göre yarım saat adımlı olur (en az 1 saat, en çok 24 saat), geçmişe açılamaz, en çok <c>horizonDays</c> gün ileri. İstemci UUID'si idempotent.
/// Beklemedeki talep de saati tutar (ilk isteyen tutar).
/// </summary>
[RequirePermission(Perm.Water.RequestOwn, Perm.Water.Request, Perm.Machine.RequestOwn, Perm.Machine.Request)]
public sealed record CreateReservationCommand(Guid? ClientId, Guid ResourceId, DateTimeOffset StartAt, DateTimeOffset EndAt, Guid? HouseholdId, string? OverrideReason, string? Note)
    : ICommand<CreateReservationResultDto>, IOnBehalfOfHousehold
{
    public Guid? OnBehalfOfHouseholdId => HouseholdId;
}

internal sealed class CreateReservationValidator : AbstractValidator<CreateReservationCommand>
{
    public CreateReservationValidator()
    {
        RuleFor(x => x.ResourceId).NotEmpty();
        RuleFor(x => x.Note).MaximumLength(300);
        RuleFor(x => x.OverrideReason).MaximumLength(300);
    }
}

internal sealed class CreateReservationHandler(
    AppDbContext db, ICurrentUser user, IAuditContext audit, IHouseholdNotifier notifier, IOptions<ReservationOptions> options, TimeProvider time)
    : ICommandHandler<CreateReservationCommand, CreateReservationResultDto>
{
    public async Task<CreateReservationResultDto> Handle(CreateReservationCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var resource = await db.ReservationResources.AsNoTracking().FirstOrDefaultAsync(r => r.Id == c.ResourceId, ct) ?? throw ReservationAccess.ResourceNotFound();
        var kind = resource.Kind;

        // İki yol: householdId verilmişse personel yolu (Request izni; kendi hanesi dahil), verilmemişse çiftçi yolu (Request.Own; kendi hanesi).
        Guid householdId;
        bool staffPath;
        var staffPerm = user.HasPermission(ReservationAccess.RequestPerm(kind));
        var ownPerm = ReservationAccess.HasOwn(user, kind);
        if (c.HouseholdId is { } given)
        {
            if (staffPerm) { householdId = given; staffPath = true; }
            else if (ownPerm && given == user.HouseholdId) { householdId = given; staffPath = false; }
            else throw ReservationAccess.Forbidden("Bu hane adına rezervasyon talebi açma yetkiniz yok.");
        }
        else if (ownPerm) { householdId = user.HouseholdId!.Value; staffPath = false; }
        else if (staffPerm) throw new ApiException(ApiErrorCodes.BadRequest, "Hane seçilmelidir.");
        else throw ReservationAccess.Forbidden("Bu tür için rezervasyon talebi açma yetkiniz yok.");
        audit.OnBehalfOfHouseholdId = householdId;

        var now = time.GetUtcNow();
        var start = c.StartAt.ToUniversalTime();
        var end = c.EndAt.ToUniversalTime();

        if (c.ClientId is { } clientId)
        {
            // Aynı istemci UUID'siyle eşzamanlı tekrar: ikinci istek kilidi bekler, ilkinin kaydını görür (UUID uzayı rezervasyon kimlikleriyle çakışmaz).
            await AdvisoryLocks.Acquire(db, AdvisoryLocks.Reservation(clientId), ct);
            var byClient = await db.Reservations.AsNoTracking().FirstOrDefaultAsync(r => r.ClientId == clientId, ct);
            if (byClient is not null)
            {
                if (byClient.HouseholdId != householdId || byClient.RequestedResourceId != c.ResourceId || byClient.RequestedStartAt != start || byClient.RequestedEndAt != end)
                    throw new ApiException(ApiErrorCodes.ClientIdReused, "Bu istemci kimliği farklı bir rezervasyon talebi için kullanılmış; yeni bir kimlikle gönderin.", StatusCodes.Status409Conflict);
                var again = await ReservationAccess.LoadSettings(db, options, ct);
                return new CreateReservationResultDto((await ReservationAccess.ToDtos(db, user, [byClient], again, now, ct))[0], true);
            }
        }

        var settings = await ReservationAccess.LoadSettings(db, options, ct);
        if (ReservationRules.ValidateSlot(start, end, now, settings.HorizonDays) is { } slotError) throw ReservationAccess.ToException(slotError);
        await ReservationAccess.EnsureHouseholdActive(db, householdId, "rezervasyon talebi açılamaz", ct);
        await ReservationAccess.EnsureBookable(db, resource, ct);

        // Süresi geçmiş bekleyen talepler (işçi gecikmişse) kaynak kilidinden ÖNCE düşürülür; sonra kaynak kilidi: çakışma ve ara süresi denetimi aynı kaynakta serileşir.
        await ReservationAccess.ExpireStaleOnResource(db, notifier, resource.Id, now, ct);
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.ReservationResource(resource.Id), ct);
        await ReservationAccess.EnsureNoOverlap(db, resource.Id, start, end, null, now, ct);

        var exceeded = false;
        var forSelf = false;
        string? exceedReason = null;
        ReservationAccess.LimitViolation? exceedViolation = null;
        if (await ReservationAccess.CheckLimits(db, resource, settings, householdId, start, end, null, now, ct) is { } violation)
        {
            if (!staffPath) throw ReservationAccess.ViolationException(violation, canOverride: false);
            if (!ReservationText.ValidReason(c.OverrideReason)) throw ReservationAccess.ViolationException(violation, canOverride: true);
            exceeded = true;
            exceedViolation = violation;
            exceedReason = c.OverrideReason!.Trim();
            forSelf = householdId == user.HouseholdId;
            if (forSelf) audit.IsSelfApproval = true; // çalışan kendi hanesi için sınırı aştı: "kendi talebi" işareti
            audit.Note = exceedReason;
        }

        var reservation = new Reservation
        {
            Id = Guid.CreateVersion7(), ClientId = c.ClientId, ResourceId = resource.Id, Kind = kind, HouseholdId = householdId, Status = ReservationStatus.Pending,
            StartAt = start, EndAt = end, RequestedStartAt = start, RequestedEndAt = end, RequestedResourceId = resource.Id, Note = ReservationText.Clean(c.Note),
            RequestedByUserId = me, RequestedAt = now, ExceededLimit = exceeded, ExceedReason = exceedReason, ExceededByUserId = exceeded ? me : null, ExceededForSelf = forSelf,
        };
        if (exceedViolation is not null) ReservationAccess.StampViolation(reservation, exceedViolation);
        db.Reservations.Add(reservation);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return new CreateReservationResultDto((await ReservationAccess.ToDtos(db, user, [reservation], settings, now, ct))[0], false);
    }
}

// ---- Onay ----
/// <summary>
/// Talebi onaylar (<c>Water.Approve</c> / <c>Machine.Approve</c>). İstenirse saati (ve aynı türdeki kaynağı) değiştirerek onaylar; ilk istenen saat ve kaynak saklanır, çiftçiye eski ve yeni saat bildirilir.
/// Makinede operatör atama zorunludur (operatör: makine onay izinli aktif kullanıcı; aynı saatte başka onaylı işi olamaz). Değişen saat/kaynakta üst sınır ve ara süresi yeniden denetlenir;
/// aşım yalnızca <c>overrideReason</c> ile yapılır (işaretlenir). Çakışma aşılamaz. Başlama saati geçmiş talep (süre düştü) ve havuzunda su olmayan kuyu onaylanamaz. Rezervasyon gününde saat ücreti yoksa 409 <c>price_not_defined</c>.
/// Onaylayan talebi açan kişiyse ya da talep kendi hanesine aitse "kendi talebini onayladı" işaretlenir.
/// </summary>
[RequirePermission(Perm.Water.Approve, Perm.Machine.Approve)]
public sealed record ApproveReservationCommand(Guid ReservationId, DateTimeOffset? StartAt, DateTimeOffset? EndAt, Guid? ResourceId, Guid? OperatorUserId, string? OverrideReason, string? Note)
    : ICommand<ReservationDto>;

internal sealed class ApproveReservationValidator : AbstractValidator<ApproveReservationCommand>
{
    public ApproveReservationValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
        RuleFor(x => x.Note).MaximumLength(300);
        RuleFor(x => x.OverrideReason).MaximumLength(300);
        RuleFor(x => x).Must(x => (x.StartAt is null) == (x.EndAt is null)).WithMessage("Saati değiştirmek için başlangıç ve bitiş birlikte verilmelidir.").OverridePropertyName("StartAt");
    }
}

internal sealed class ApproveReservationHandler(
    AppDbContext db, IPriceCatalog prices, ICurrentUser user, IAuditContext audit, IHouseholdNotifier notifier, IOptions<ReservationOptions> options, TimeProvider time)
    : ICommandHandler<ApproveReservationCommand, ReservationDto>
{
    public async Task<ReservationDto> Handle(ApproveReservationCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.Reservations.AsNoTracking().Where(r => r.Id == c.ReservationId).Select(r => new { r.HouseholdId, r.Kind, r.ResourceId }).FirstOrDefaultAsync(ct) ?? throw ReservationAccess.NotFound();
        if (!ReservationAccess.CanApprove(user, head.Kind)) throw ReservationAccess.Forbidden("Bu türdeki rezervasyonları onaylama yetkiniz yok.");
        audit.OnBehalfOfHouseholdId = head.HouseholdId;

        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Reservation(c.ReservationId), ct);
        var r = await db.Reservations.FirstAsync(x => x.Id == c.ReservationId, ct); // kilitten SONRA taze okuma
        if (r.Status != ReservationStatus.Pending) throw ReservationAccess.InvalidState("Onay", r.Status);
        var now = time.GetUtcNow();
        if (ReservationRules.IsStalePending(r.Status, r.StartAt, now))
            throw new ApiException(ApiErrorCodes.ReservationExpired, "Bu talebin başlama saati geldi/geçti ve onaylanmadığı için düştü; yeniden talep edilmelidir.", StatusCodes.Status409Conflict);

        var targetId = c.ResourceId ?? r.ResourceId;
        var target = await db.ReservationResources.AsNoTracking().FirstOrDefaultAsync(x => x.Id == targetId, ct) ?? throw ReservationAccess.ResourceNotFound();
        if (target.Kind != r.Kind) throw new ApiException(ApiErrorCodes.BadRequest, "Yalnızca aynı türdeki kaynak seçilebilir.");

        // Hedef kaynaktaki süresi geçmiş bekleyenleri düşür (kaynak kilidinden önce), sonra kaynak kilitleri (gerekirse iki kaynak): kimliğe göre SIRALI (kilitlenme olmasın).
        await ReservationAccess.ExpireStaleOnResource(db, notifier, targetId, now, ct);
        foreach (var id in new[] { r.ResourceId, targetId }.Distinct().OrderBy(x => x)) await AdvisoryLocks.Acquire(db, AdvisoryLocks.ReservationResource(id), ct);

        var settings = await ReservationAccess.LoadSettings(db, options, ct);
        var newStart = c.StartAt?.ToUniversalTime() ?? r.StartAt;
        var newEnd = c.EndAt?.ToUniversalTime() ?? r.EndAt;
        var timeChanged = newStart != r.StartAt || newEnd != r.EndAt;
        var resourceChanged = targetId != r.ResourceId;
        if (timeChanged && ReservationRules.ValidateSlot(newStart, newEnd, now, settings.HorizonDays) is { } slotError) throw ReservationAccess.ToException(slotError);

        await ReservationAccess.EnsureHouseholdActive(db, r.HouseholdId, "rezervasyon onaylanamaz", ct);
        await ReservationAccess.EnsureBookable(db, target, ct);
        // Ücretsiz onay yok: fiyat geriye dönük girilemediği için ücreti olmayan günde yapılan işin borcu sonradan yazılamazdı.
        if (await ReservationCharging.FindPrice(db, prices, target.PriceItemId, newStart, ct) is null)
            throw new ApiException(ApiErrorCodes.PriceNotDefined, $"{target.Name} için rezervasyon gününde geçerli saat ücreti yok; muhasebe ücreti girmeden onaylanamaz.", StatusCodes.Status409Conflict);
        await ReservationAccess.EnsureNoOverlap(db, targetId, newStart, newEnd, r.Id, now, ct);

        if (timeChanged || resourceChanged)
        {
            if (await ReservationAccess.CheckLimits(db, target, settings, r.HouseholdId, newStart, newEnd, r.Id, now, ct) is { } violation)
            {
                // Eski gerekçe yalnızca ihlal TÜRÜ değişmediyse ve şiddeti artmadıysa korunur (eski gerekçe + eski aşımı yapan kişi); aksi halde ONAYLAYANDAN gerekçe istenir
                // ve aşımı yapan onaylayan olur (başkasının gerekçesi onun adına yeni bir ihlale uygulanmaz).
                var keepOld = r.ExceededLimit && ReservationText.ValidReason(r.ExceedReason) && ReservationRules.CanKeepOldOverride(
                    r.ExceedMaxDuration, r.ExceedMinGap, r.ExceedOpenLimit, r.ExceededHours, r.ExceededGapShortfallHours, r.ExceededOpenCount,
                    violation.MaxDuration, violation.MinGap, violation.OpenLimit, violation.Hours, violation.GapShortfallHours, violation.OpenCount);
                if (!keepOld)
                {
                    if (!ReservationText.ValidReason(c.OverrideReason)) throw ReservationAccess.ViolationException(violation, canOverride: true);
                    r.ExceedReason = c.OverrideReason!.Trim();
                    r.ExceededByUserId = me;
                    r.ExceededForSelf = r.HouseholdId == user.HouseholdId;
                    audit.Note = r.ExceedReason;
                }
                r.ExceededLimit = true;
                ReservationAccess.StampViolation(r, violation);
            }
            else ReservationAccess.ClearViolation(r); // işaret güncel saatin durumunu yansıtır (geçmiş audit'te)
        }

        Guid? operatorId = null;
        if (r.Kind == ResourceKind.Machine)
        {
            operatorId = c.OperatorUserId ?? throw new ApiException(ApiErrorCodes.OperatorRequired, "Makine işi için operatör seçilmelidir.", StatusCodes.Status400BadRequest);
            await ReservationAccess.EnsureOperator(db, operatorId.Value, ct);
            await EnsureOperatorFree(db, operatorId.Value, newStart, newEnd, r.Id, ct);
        }
        else if (c.OperatorUserId is not null) throw new ApiException(ApiErrorCodes.BadRequest, "Kuyu rezervasyonuna operatör atanmaz.");

        var requestedResourceName = r.RequestedResourceId != targetId
            ? await db.ReservationResources.AsNoTracking().Where(x => x.Id == r.RequestedResourceId).Select(x => x.Name).FirstAsync(ct) : null;
        r.ResourceId = targetId;
        r.StartAt = newStart;
        r.EndAt = newEnd;
        r.Status = ReservationStatus.Approved;
        r.DecidedByUserId = me;
        r.DecidedAt = now;
        r.DecisionNote = ReservationText.Clean(c.Note);
        r.OperatorUserId = operatorId;
        r.OperatorAssignedByUserId = operatorId is null ? null : me;
        var self = ReservationRules.IsSelfApproval(me, r.RequestedByUserId, user.HouseholdId, r.HouseholdId);
        audit.IsSelfApproval = audit.IsSelfApproval || self;
        r.SelfApproved = self;

        var (title, body, sms) = ReservationNotificationText.Approved(target.Name, newStart, newEnd, r.RequestedStartAt, r.RequestedEndAt, requestedResourceName);
        await notifier.Notify(r.HouseholdId, NotificationTypes.ReservationApproved, title, body, sms, me, ct);
        if (operatorId is { } op && op != me)
        {
            var (ot, ob) = ReservationNotificationText.OperatorAssigned(target.Name, newStart, newEnd);
            db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), UserId = op, Type = NotificationTypes.ReservationOperatorAssigned, Title = ot, Body = ob, CreatedAt = now });
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        return (await ReservationAccess.ToDtos(db, user, [r], settings, now, ct))[0];
    }

    /// <summary>Operatörün aynı saatte başka onaylı işi var mı (ön kontrol; DB exclusion constraint son savunma).</summary>
    internal static async Task EnsureOperatorFree(AppDbContext db, Guid operatorUserId, DateTimeOffset start, DateTimeOffset end, Guid exceptReservationId, CancellationToken ct)
    {
        if (await db.Reservations.AsNoTracking().AnyAsync(x => x.OperatorUserId == operatorUserId && x.Id != exceptReservationId && x.Status == ReservationStatus.Approved && x.StartAt < end && start < x.EndAt, ct))
            throw new ApiException(ApiErrorCodes.OperatorConflict, "Seçilen operatörün bu saatte başka bir onaylı işi var.", StatusCodes.Status409Conflict);
    }
}

// ---- Red ----
/// <summary>Talebi reddeder; gerekçe zorunludur (uygulama içi bildirimde yazar; SMS ve push'ta yazmaz). Süresi düşmüş talep reddedilemez.</summary>
[RequirePermission(Perm.Water.Approve, Perm.Machine.Approve)]
public sealed record RejectReservationCommand(Guid ReservationId, string Reason) : ICommand<ReservationDto>;

internal sealed class RejectReservationValidator : AbstractValidator<RejectReservationCommand>
{
    public RejectReservationValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Red gerekçesi zorunludur.").MinimumLength(3).MaximumLength(300);
    }
}

internal sealed class RejectReservationHandler(AppDbContext db, ICurrentUser user, IAuditContext audit, IHouseholdNotifier notifier, IOptions<ReservationOptions> options, TimeProvider time)
    : ICommandHandler<RejectReservationCommand, ReservationDto>
{
    public async Task<ReservationDto> Handle(RejectReservationCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.Reservations.AsNoTracking().Where(r => r.Id == c.ReservationId).Select(r => new { r.HouseholdId, r.Kind }).FirstOrDefaultAsync(ct) ?? throw ReservationAccess.NotFound();
        if (!ReservationAccess.CanApprove(user, head.Kind)) throw ReservationAccess.Forbidden("Bu türdeki rezervasyonları reddetme yetkiniz yok.");
        audit.OnBehalfOfHouseholdId = head.HouseholdId;
        audit.Note = c.Reason.Trim();
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Reservation(c.ReservationId), ct);
        var r = await db.Reservations.FirstAsync(x => x.Id == c.ReservationId, ct);
        if (r.Status != ReservationStatus.Pending) throw ReservationAccess.InvalidState("Red", r.Status);
        var now = time.GetUtcNow();
        if (ReservationRules.IsStalePending(r.Status, r.StartAt, now))
            throw new ApiException(ApiErrorCodes.ReservationExpired, "Bu talebin başlama saati geçti ve onaylanmadığı için düştü.", StatusCodes.Status409Conflict);

        audit.IsSelfApproval = ReservationRules.IsSelfApproval(me, r.RequestedByUserId, user.HouseholdId, r.HouseholdId);
        r.Status = ReservationStatus.Rejected;
        r.DecidedByUserId = me;
        r.DecidedAt = now;
        r.DecisionNote = c.Reason.Trim();
        var resourceName = await db.ReservationResources.AsNoTracking().Where(x => x.Id == r.ResourceId).Select(x => x.Name).FirstAsync(ct);
        var (title, body, sms) = ReservationNotificationText.Rejected(resourceName, r.StartAt, r.EndAt, r.DecisionNote);
        await notifier.Notify(r.HouseholdId, NotificationTypes.ReservationRejected, title, body, sms, me, ct);
        await db.SaveChangesAsync(ct);
        return (await ReservationAccess.ToDtos(db, user, [r], await ReservationAccess.LoadSettings(db, options, ct), now, ct))[0];
    }
}

// ---- İptal ----
/// <summary>
/// Rezervasyonu iptal eder. Çiftçi (kendi hanesi) beklemedekini her zaman, onaylıyı başlangıca "çiftçi iptal süresi" (varsayılan 12 saat) saatten FAZLA varken gerekçesiz iptal eder;
/// daha geç kalırsa 409 <c>reservation_cancel_window</c> (kooperatifi arar). Talebi açan kişi beklemedeki talebini gerekçesiz iptal eder. Onay yetkisi olan çalışan, tamamlanmamış
/// beklemede/onaylı rezervasyonu her zaman GEREKÇEYLE iptal eder; haneye bildirim gider (gerekçe SMS'te yazmaz), atanmış operatöre iş kaldırıldı bildirimi gider.
/// </summary>
[RequirePermission(Perm.Water.RequestOwn, Perm.Water.Request, Perm.Water.Approve, Perm.Machine.RequestOwn, Perm.Machine.Request, Perm.Machine.Approve)]
public sealed record CancelReservationCommand(Guid ReservationId, string? Reason) : ICommand<ReservationDto>;

internal sealed class CancelReservationValidator : AbstractValidator<CancelReservationCommand>
{
    public CancelReservationValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
        RuleFor(x => x.Reason).MaximumLength(300);
    }
}

internal sealed class CancelReservationHandler(AppDbContext db, ICurrentUser user, IAuditContext audit, IHouseholdNotifier notifier, IOptions<ReservationOptions> options, TimeProvider time)
    : ICommandHandler<CancelReservationCommand, ReservationDto>
{
    public async Task<ReservationDto> Handle(CancelReservationCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.Reservations.AsNoTracking().Where(r => r.Id == c.ReservationId).Select(r => new { r.HouseholdId, r.Kind }).FirstOrDefaultAsync(ct) ?? throw ReservationAccess.NotFound();
        ReservationAccess.EnsureCanView(user, head.Kind, head.HouseholdId); // başkasının rezervasyonu "yok" gibi
        // Salt okur görüntüleyici (yönetim kurulu: Reservations.Rules.Manage) görür ama iptal edemez: hiçbir iptal yetkisi yoksa durum ne olursa olsun 403.
        if (!(ReservationAccess.HasOwn(user, head.Kind) && user.HouseholdId == head.HouseholdId) && !user.HasPermission(ReservationAccess.RequestPerm(head.Kind)) && !ReservationAccess.CanApprove(user, head.Kind))
            throw ReservationAccess.Forbidden("Bu rezervasyonu iptal etme yetkiniz yok.");
        audit.OnBehalfOfHouseholdId = head.HouseholdId;
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Reservation(c.ReservationId), ct);
        var r = await db.Reservations.FirstAsync(x => x.Id == c.ReservationId, ct);
        var now = time.GetUtcNow();
        var settings = await ReservationAccess.LoadSettings(db, options, ct);

        var decision = ReservationRules.EvaluateCancel(r.Status, r.StartAt, now, settings.FarmerCancelHoursBefore,
            ReservationAccess.HasOwn(user, r.Kind) && user.HouseholdId == r.HouseholdId, r.RequestedByUserId == me && user.HasPermission(ReservationAccess.RequestPerm(r.Kind)),
            ReservationAccess.CanApprove(user, r.Kind));
        switch (decision)
        {
            case ReservationCancelDecision.InvalidState: throw ReservationAccess.InvalidState("İptal", r.Status);
            case ReservationCancelDecision.TooLate:
                throw new ApiException(ApiErrorCodes.ReservationCancelWindow,
                    $"Onaylı rezervasyon başlangıca {settings.FarmerCancelHoursBefore} saatten az kala iptal edilemez; lütfen kooperatifi arayın.", StatusCodes.Status409Conflict);
            case ReservationCancelDecision.NotAllowed:
                throw ReservationAccess.Forbidden("Bu rezervasyonu yalnızca hanenin kendisi, talebi açan kişi ya da onay yetkisi olan çalışan iptal edebilir.");
            case ReservationCancelDecision.AllowedAsStaff:
                if (!ReservationText.ValidReason(c.Reason)) throw new ApiException(ApiErrorCodes.BadRequest, "Çalışan iptali için gerekçe (en az 3 karakter) zorunludur.");
                audit.Note = c.Reason!.Trim();
                audit.IsSelfApproval = ReservationRules.IsSelfApproval(me, r.RequestedByUserId, user.HouseholdId, r.HouseholdId);
                break;
        }
        if (ReservationRules.IsStalePending(r.Status, r.StartAt, now))
            throw new ApiException(ApiErrorCodes.ReservationExpired, "Bu talebin başlama saati geçti ve onaylanmadığı için düştü.", StatusCodes.Status409Conflict);

        var wasApproved = r.Status == ReservationStatus.Approved;
        r.Status = ReservationStatus.Cancelled;
        r.CancelledByUserId = me;
        r.CancelledAt = now;
        r.CancelReason = ReservationText.Clean(c.Reason);
        var resourceName = await db.ReservationResources.AsNoTracking().Where(x => x.Id == r.ResourceId).Select(x => x.Name).FirstAsync(ct);
        // Çiftçinin kendisi iptal ettiyse bildirim gitmez (Notify atlar); başkası iptal ettiyse haneye gider.
        var (title, body, sms) = ReservationNotificationText.CancelledByStaff(resourceName, r.StartAt, r.EndAt, r.CancelReason);
        await notifier.Notify(r.HouseholdId, NotificationTypes.ReservationCancelled, title, body, sms, me, ct);
        if (wasApproved && r.OperatorUserId is { } op && op != me)
        {
            var (ot, ob) = ReservationNotificationText.OperatorReleased(resourceName, r.StartAt, r.EndAt);
            db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), UserId = op, Type = NotificationTypes.ReservationOperatorReleased, Title = ot, Body = ob, CreatedAt = now });
        }
        await db.SaveChangesAsync(ct);
        return (await ReservationAccess.ToDtos(db, user, [r], settings, now, ct))[0];
    }
}

// ---- Operatör değiştirme ----
/// <summary>Onaylı makine işinin operatörünü değiştirir (<c>Machine.Approve</c>); yeni operatör aynı saatte başka onaylı işe sahip olamaz. Yeni operatöre iş atandı, eskisine kaldırıldı bildirimi gider.</summary>
[RequirePermission(Perm.Machine.Approve)]
public sealed record ChangeReservationOperatorCommand(Guid ReservationId, Guid OperatorUserId) : ICommand<ReservationDto>;

internal sealed class ChangeReservationOperatorValidator : AbstractValidator<ChangeReservationOperatorCommand>
{
    public ChangeReservationOperatorValidator()
    {
        RuleFor(x => x.ReservationId).NotEmpty();
        RuleFor(x => x.OperatorUserId).NotEmpty();
    }
}

internal sealed class ChangeReservationOperatorHandler(AppDbContext db, ICurrentUser user, IAuditContext audit, IOptions<ReservationOptions> options, TimeProvider time)
    : ICommandHandler<ChangeReservationOperatorCommand, ReservationDto>
{
    public async Task<ReservationDto> Handle(ChangeReservationOperatorCommand c, CancellationToken ct)
    {
        var me = user.UserId!.Value;
        var head = await db.Reservations.AsNoTracking().Where(r => r.Id == c.ReservationId).Select(r => new { r.HouseholdId, r.Kind }).FirstOrDefaultAsync(ct) ?? throw ReservationAccess.NotFound();
        if (head.Kind != ResourceKind.Machine) throw new ApiException(ApiErrorCodes.BadRequest, "Yalnızca makine rezervasyonunun operatörü olur.");
        audit.OnBehalfOfHouseholdId = head.HouseholdId;
        await AdvisoryLocks.Acquire(db, AdvisoryLocks.Reservation(c.ReservationId), ct);
        var r = await db.Reservations.FirstAsync(x => x.Id == c.ReservationId, ct);
        if (r.Status != ReservationStatus.Approved) throw ReservationAccess.InvalidState("Operatör değişikliği", r.Status);
        var now = time.GetUtcNow();
        if (r.EndAt <= now)
            throw new ApiException(ApiErrorCodes.ReservationInvalidState, "İşin bitişi geçmiş; operatör değiştirilemez (kullanım girişi ve düzeltme ayrı yapılır).", StatusCodes.Status409Conflict);
        audit.IsSelfApproval = ReservationRules.IsSelfApproval(me, r.RequestedByUserId, user.HouseholdId, r.HouseholdId);
        var resourceName = await db.ReservationResources.AsNoTracking().Where(x => x.Id == r.ResourceId).Select(x => x.Name).FirstAsync(ct);
        if (r.OperatorUserId != c.OperatorUserId)
        {
            await ReservationAccess.EnsureOperator(db, c.OperatorUserId, ct);
            await ApproveReservationHandler.EnsureOperatorFree(db, c.OperatorUserId, r.StartAt, r.EndAt, r.Id, ct);
            var old = r.OperatorUserId;
            r.OperatorUserId = c.OperatorUserId;
            r.OperatorAssignedByUserId = me;
            if (c.OperatorUserId != me)
            {
                var (t, b) = ReservationNotificationText.OperatorAssigned(resourceName, r.StartAt, r.EndAt);
                db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), UserId = c.OperatorUserId, Type = NotificationTypes.ReservationOperatorAssigned, Title = t, Body = b, CreatedAt = now });
            }
            if (old is { } o && o != me)
            {
                var (t, b) = ReservationNotificationText.OperatorReleased(resourceName, r.StartAt, r.EndAt);
                db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), UserId = o, Type = NotificationTypes.ReservationOperatorReleased, Title = t, Body = b, CreatedAt = now });
            }
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (DatabaseErrors.ToConflict(ex) is { } mapped) { throw mapped; }
        }
        return (await ReservationAccess.ToDtos(db, user, [r], await ReservationAccess.LoadSettings(db, options, ct), now, ct))[0];
    }
}
