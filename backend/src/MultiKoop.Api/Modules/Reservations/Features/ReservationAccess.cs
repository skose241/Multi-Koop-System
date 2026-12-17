using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Households.Domain;
using MultiKoop.Api.Modules.Prices.Services;
using MultiKoop.Api.Modules.Reservations.Domain;

namespace MultiKoop.Api.Modules.Reservations.Features;

public sealed record WaterPoolDto(
    Guid Id, string Name, bool IsActive, PoolWaterStatus WaterStatus, DateTimeOffset? StatusChangedAt, string? StatusChangedByName, string? StatusNote, int WellCount);

public sealed record PoolStatusChangeDto(Guid Id, PoolWaterStatus Status, string? Note, string? ChangedByName, DateTimeOffset ChangedAt);

/// <param name="MaxHours">Geçerli tek seferlik üst sınır (kuyu: kooperatif ayarı; makine: makineye özel, boşsa sınır yok).</param>
/// <param name="MinGapHours">Aynı hane + aynı kaynak için iki rezervasyon arası en az süre (saat); boşsa sınır yok.</param>
/// <param name="CurrentHourlyPrice">Şu an geçerli saat ücreti (fiyat girilmemişse null).</param>
public sealed record ReservationResourceDto(
    Guid Id, ResourceKind Kind, string Name, bool IsActive, Guid? PoolId, string? PoolName, PoolWaterStatus? PoolWaterStatus,
    decimal? MaxHours, int? MinGapHours, decimal? CurrentHourlyPrice, string? Note);

public sealed record ReservationSettingsDto(decimal WaterMaxHours, int WaterMinGapHours, int HorizonDays, int FarmerCancelHoursBefore, int MachineMaxOpenRequests, DateTimeOffset? UpdatedAt);

/// <param name="IsExpiredNow">Bekleyen talep başlama saatine kadar onaylanmadı (süre dolumu işi durumu henüz Expired yapmamış olabilir); saati tutmaz, onaylanamaz.</param>
/// <param name="RequestedResourceName">Onayda kaynak değiştirildiyse ilk istenen kaynağın adı (aksi halde null).</param>
/// <param name="RequestedOnBehalf">Talep hane sorumlusu dışında biri (personel) tarafından, hane adına açıldı.</param>
/// <param name="DecidedByName">Onaylayan/reddeden; yalnızca personele döner.</param>
/// <param name="SelfApproved">"Kendi talebini onayladı" işareti; yalnızca personele döner.</param>
/// <param name="ExceededLimit">Üst sınır / ara süresi çalışan tarafından gerekçeyle aşıldı; yalnızca personele döner.</param>
/// <param name="ExceededForSelf">Aşımı yapan çalışan kendi hanesi için yaptı ("kendi talebi"); yalnızca personele döner.</param>
/// <param name="LateEntered">Kullanım gününün dönemi kapandığı için borç şimdiki açık döneme "geç girilen kullanım" olarak yazıldı (gerçek tarih ve o günün fiyatı korunur).</param>
/// <param name="ExceededOpenLimit">Aşılan sınır türleri (yalnızca personele): hane aynı makinede açık iş sınırını aştı.</param>
/// <param name="UnitPrice">Kullanım gününde geçerli saat ücreti (snapshot); yalnızca tamamlanmış rezervasyonda.</param>
public sealed record ReservationDto(
    Guid Id, Guid? ClientId, ResourceKind Kind, Guid ResourceId, string ResourceName, Guid? PoolId, string? PoolName,
    Guid HouseholdId, string MemberNo, string HouseholdName,
    DateTimeOffset StartAt, DateTimeOffset EndAt, decimal Hours, ReservationStatus Status, bool IsExpiredNow,
    DateTimeOffset RequestedStartAt, DateTimeOffset RequestedEndAt, bool TimeChanged, string? RequestedResourceName, string? Note,
    string? RequestedByName, DateTimeOffset RequestedAt, bool RequestedOnBehalf,
    string? DecidedByName, DateTimeOffset? DecidedAt, string? DecisionNote, bool? SelfApproved,
    Guid? OperatorUserId, string? OperatorName,
    bool? ExceededLimit, string? ExceedReason, string? ExceededByName, bool? ExceededForSelf, bool? ExceededMaxDuration, bool? ExceededMinGap, bool? ExceededOpenLimit,
    DateTimeOffset? ExpiredAt, string? CancelledByName, DateTimeOffset? CancelledAt, string? CancelReason,
    DateTimeOffset? ActualStartAt, decimal? ActualHours, decimal? UnitPrice, decimal? ChargeAmount, string? CompletedByName, DateTimeOffset? CompletedAt, int CorrectionCount, bool LateEntered,
    string? NotUsedByName, DateTimeOffset? NotUsedAt, string? NotUsedReason,
    bool CanCancel, bool CanApprove, bool CanComplete, bool CanMarkNotUsed, bool CanCorrect, bool CanChangeOperator);

public sealed record CreateReservationResultDto(ReservationDto Reservation, bool AlreadyExisted);

public sealed record ReservationCorrectionDto(
    int Revision, ReservationStatus OldStatus, ReservationStatus NewStatus, DateTimeOffset? OldActualStartAt, decimal? OldActualHours, decimal? OldChargeAmount,
    DateTimeOffset? NewActualStartAt, decimal? NewActualHours, decimal? NewChargeAmount, string Reason, string? CorrectedByName, DateTimeOffset CorrectedAt);

public sealed record ReservationDetailDto(ReservationDto Reservation, IReadOnlyList<ReservationCorrectionDto>? Corrections);

internal static class ReservationAccess
{
    public static ApiException NotFound() => new(ApiErrorCodes.NotFound, "Rezervasyon bulunamadı.", StatusCodes.Status404NotFound);
    public static ApiException ResourceNotFound() => new(ApiErrorCodes.NotFound, "Kuyu/makine bulunamadı.", StatusCodes.Status404NotFound);
    public static ApiException Forbidden(string message) => new(ApiErrorCodes.Forbidden, message, StatusCodes.Status403Forbidden);

    public static string OwnPerm(ResourceKind k) => k == ResourceKind.Well ? Perm.Water.RequestOwn : Perm.Machine.RequestOwn;
    public static string RequestPerm(ResourceKind k) => k == ResourceKind.Well ? Perm.Water.Request : Perm.Machine.Request;
    public static string ApprovePerm(ResourceKind k) => k == ResourceKind.Well ? Perm.Water.Approve : Perm.Machine.Approve;

    public static bool HasOwn(ICurrentUser user, ResourceKind k) => user.HasPermission(OwnPerm(k)) && user.HouseholdId is not null;
    public static bool CanApprove(ICurrentUser user, ResourceKind k) => user.HasPermission(ApprovePerm(k));

    /// <summary>
    /// Bu türde personel (tüm hanelerin rezervasyonlarını ve personele özel alanları görür): talep alma ya da onay yetkisi. <c>Reservations.Rules.Manage</c> (yönetim kurulu) iki türde de
    /// SALT OKUR görür (takvim, liste, ayrıntı, düzeltme geçmişi, aşım/kendi onayı süzgeçleri); hiçbir işlem yetkisi kazanmaz (Can* bayrakları ve işlem yolları ayrı izinlere bakar).
    /// </summary>
    public static bool IsStaff(ICurrentUser user, ResourceKind k) => user.HasAnyPermission(RequestPerm(k), ApprovePerm(k), Perm.Reservations.RulesManage);

    /// <summary>Havuz notu / kaynak iç notu gibi personele özel tanım alanlarını görebilir mi (tür gözetmez).</summary>
    public static bool IsPersonnel(ICurrentUser user) =>
        user.HasAnyPermission(Perm.Water.Request, Perm.Water.Approve, Perm.Machine.Request, Perm.Machine.Approve, Perm.Reservations.RulesManage);

    public static IReadOnlyList<ResourceKind> StaffKinds(ICurrentUser user) =>
        new[] { ResourceKind.Well, ResourceKind.Machine }.Where(k => IsStaff(user, k)).ToList();

    /// <summary>Tür için herhangi bir rezervasyon izni (kendi hanesi dahil): kaynak listesi/müsaitlik için.</summary>
    public static bool CanUseKind(ICurrentUser user, ResourceKind k) => user.HasAnyPermission(OwnPerm(k), RequestPerm(k), ApprovePerm(k)) || user.HasPermission(Perm.Reservations.RulesManage);

    /// <summary>Çiftçi yalnızca kendi hanesinin rezervasyonunu görür; başkasınınki "yok" gibi (404).</summary>
    public static void EnsureCanView(ICurrentUser user, ResourceKind kind, Guid householdId)
    {
        if (IsStaff(user, kind)) return;
        if (HasOwn(user, kind) && user.HouseholdId == householdId) return;
        throw NotFound();
    }

    public static async Task<ReservationSettingsValues> LoadSettings(AppDbContext db, IOptions<ReservationOptions> options, CancellationToken ct)
    {
        var s = await db.ReservationSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var o = options.Value;
        return s is null
            ? new ReservationSettingsValues(o.DefaultWaterMaxHours, o.DefaultWaterMinGapHours, o.DefaultHorizonDays, o.DefaultFarmerCancelHoursBefore, o.DefaultMachineMaxOpenRequests)
            : new ReservationSettingsValues(s.WaterMaxHours, s.WaterMinGapHours, s.HorizonDays, s.FarmerCancelHoursBefore, s.MachineMaxOpenRequests);
    }

    public static ResourceLimits LimitsOf(ReservationResource r, ReservationSettingsValues s) => ReservationRules.LimitsFor(r.Kind, s, r.MaxHours, r.MinGapHours);

    public static ApiException InvalidState(string what, ReservationStatus status) =>
        new(ApiErrorCodes.ReservationInvalidState, $"{what} {StatusText(status)} bir rezervasyon için yapılamaz.", StatusCodes.Status409Conflict);

    public static string StatusText(ReservationStatus s) => s switch
    {
        ReservationStatus.Pending => "beklemede olan",
        ReservationStatus.Approved => "onaylanmış",
        ReservationStatus.Rejected => "reddedilmiş",
        ReservationStatus.Cancelled => "iptal edilmiş",
        ReservationStatus.Expired => "süresi düşmüş",
        ReservationStatus.Completed => "tamamlanmış",
        ReservationStatus.NotUsed => "kullanılmadı olarak işaretlenmiş",
        _ => s.ToString(),
    };

    public static ApiException ToException(RuleError e) => new(e.Code, e.Message, e.Code == ApiErrorCodes.BadRequest ? StatusCodes.Status400BadRequest : e.Code is ApiErrorCodes.ReservationInvalidTime or ApiErrorCodes.ReservationInvalidUsage ? StatusCodes.Status400BadRequest : StatusCodes.Status409Conflict);

    /// <summary>Hane aktif olmalı (talep/onay).</summary>
    public static async Task EnsureHouseholdActive(AppDbContext db, Guid householdId, string what, CancellationToken ct)
    {
        var status = await db.Households.AsNoTracking().Where(h => h.Id == householdId).Select(h => (HouseholdStatus?)h.Status).FirstOrDefaultAsync(ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Hane bulunamadı.", StatusCodes.Status404NotFound);
        if (status != HouseholdStatus.Active) throw new ApiException(ApiErrorCodes.Conflict, $"Hane pasif; {what}.", StatusCodes.Status409Conflict);
    }

    /// <summary>Kaynak aktif olmalı; kuyuysa havuzu aktif olmalı ve havuzda su "Yok" olmamalı (yeni talep ve onay için).</summary>
    public static async Task EnsureBookable(AppDbContext db, ReservationResource resource, CancellationToken ct)
    {
        if (!resource.IsActive) throw new ApiException(ApiErrorCodes.ResourceInactive, $"{resource.Name} şu an kullanıma kapalı (pasif).", StatusCodes.Status409Conflict);
        if (resource.Kind != ResourceKind.Well) return;
        var pool = await db.WaterPools.AsNoTracking().FirstAsync(p => p.Id == resource.PoolId, ct);
        if (!pool.IsActive) throw new ApiException(ApiErrorCodes.ResourceInactive, $"{resource.Name} kuyusunun havuzu şu an kullanıma kapalı (pasif).", StatusCodes.Status409Conflict);
        if (pool.WaterStatus == PoolWaterStatus.None)
            throw new ApiException(ApiErrorCodes.WaterUnavailable, "Bu kuyunun havuzunda şu an su yok; yeni talep alınamaz ve onaylanamaz.", StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// Başlama saati geçmiş bekleyen talepler saati tutmaz ama DB'deki exclusion constraint'te (Pending) hâlâ görünebilir (işçi gecikmişse). Bu yüzden talep/onay, KAYNAK KİLİDİNDEN ÖNCE
    /// o kaynaktaki süresi geçmiş talepleri aynı transaction'da düşürür. Her talep kendi rezervasyon kilidi altında (kimliğe göre sıralı) taze okunur: işçiyle/onayla yarışta yalnızca biri kazanır
    /// ve bildirimi yalnızca kazanan yazar. Kilit sırası: rezervasyon kilitleri -> kaynak kilidi (AdvisoryLocks 0c).
    /// </summary>
    public static async Task ExpireStaleOnResource(AppDbContext db, Notifications.IHouseholdNotifier notifier, Guid resourceId, DateTimeOffset now, CancellationToken ct)
    {
        var staleIds = await db.Reservations.AsNoTracking().Where(r => r.ResourceId == resourceId && r.Status == ReservationStatus.Pending && r.StartAt <= now)
            .OrderBy(r => r.Id).Select(r => r.Id).ToListAsync(ct);
        if (staleIds.Count == 0) return;
        var name = await db.ReservationResources.AsNoTracking().Where(r => r.Id == resourceId).Select(r => r.Name).FirstAsync(ct);
        var expired = 0;
        foreach (var id in staleIds)
        {
            await AdvisoryLocks.Acquire(db, AdvisoryLocks.Reservation(id), ct);
            var r = await db.Reservations.FirstAsync(x => x.Id == id, ct); // kilitten SONRA taze okuma
            await db.Entry(r).ReloadAsync(ct);
            if (!ReservationRules.IsStalePending(r.Status, r.StartAt, now)) continue;
            r.Status = ReservationStatus.Expired;
            r.ExpiredAt = now;
            var (title, body, sms) = ReservationNotificationText.Expired(name, r.StartAt, r.EndAt);
            await notifier.Notify(r.HouseholdId, Notifications.NotificationTypes.ReservationExpired, title, body, sms, null, ct);
            db.AuditLogs.Add(ExpiryAudit(r.HouseholdId, now)); // işçideki gibi ayrı sistem kaydı (kim: sistem; hane: talebin sahibi)
            expired++;
        }
        if (expired > 0) await db.SaveChangesAsync(ct); // yeni talep eklenmeden ÖNCE düşme yazılsın (exclusion constraint sırası)
    }

    /// <summary>Süresi dolan talep için sistem audit kaydı (işçi ve talep/onay sırasındaki tembel düşürme aynı kaydı yazar).</summary>
    public static MultiKoop.Api.Common.Auditing.AuditLog ExpiryAudit(Guid householdId, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(), OccurredAt = now, Operation = MultiKoop.Api.Modules.Access.Features.SystemAuditOperations.ReservationExpiry, Success = true,
        OnBehalfOfHouseholdId = householdId, Note = "sistem: bekleyen rezervasyon talebi başlama saatine kadar onaylanmadı",
        Details = global::System.Text.Json.JsonSerializer.Serialize(new MultiKoop.Api.Common.Auditing.AuditDetails { Summary = "Onaylanmayan rezervasyon talebi başlama saati geldiği için düştü (Expired)." }, MultiKoop.Api.Common.Auditing.AuditRecorder.Json),
        Changes = "[]",
    };

    /// <summary>
    /// Kaynak üzerindeki çakışma ön kontrolü (kaynak kilidi altında; DB exclusion constraint son savunmadır): [start,end) ile çakışan, saati fiilen tutan başka rezervasyon var mı?
    /// </summary>
    public static async Task EnsureNoOverlap(AppDbContext db, Guid resourceId, DateTimeOffset start, DateTimeOffset end, Guid? exceptReservationId, DateTimeOffset now, CancellationToken ct)
    {
        var overlap = await db.Reservations.AsNoTracking().AnyAsync(r => r.ResourceId == resourceId && r.Id != exceptReservationId
            && (r.Status == ReservationStatus.Approved || (r.Status == ReservationStatus.Pending && r.StartAt > now))
            && r.StartAt < end && start < r.EndAt, ct);
        if (overlap) throw new ApiException(ApiErrorCodes.ReservationConflict, "Seçilen saat dolu; başka bir rezervasyonla çakışıyor.", StatusCodes.Status409Conflict);
    }

    /// <summary>İhlal türleri (üçü birden olabilir) ve şiddetleri: süre (saat), ara süresi eksiği (saat), açık iş sayısı (bu iş dahil).</summary>
    public sealed record LimitViolation(bool MaxDuration, bool MinGap, bool OpenLimit, string Message, decimal Hours, decimal GapShortfallHours, int OpenCount, int OpenLimitValue);

    /// <summary>
    /// Üst sınır, iki yönlü ara süresi (aynı hane + aynı kaynak; Beklemede/Onaylı/Tamamlandı sayılır; tamamlananda gerçek bitiş/başlangıç esas) ve MAKİNEDE açık iş sınırı
    /// (aynı hane + aynı makine; geçerli bekleyen ya da onaylı, bitişi gelecekte; <paramref name="exceptReservationId"/> sayılmaz). Kaynak kilidi altında çağrılır. İhlal yoksa null.
    /// </summary>
    public static async Task<LimitViolation?> CheckLimits(
        AppDbContext db, ReservationResource resource, ReservationSettingsValues settings, Guid householdId, DateTimeOffset start, DateTimeOffset end,
        Guid? exceptReservationId, DateTimeOffset now, CancellationToken ct)
    {
        var limits = LimitsOf(resource, settings);
        var hours = ReservationRules.HoursOf(start, end);
        var maxViolated = ReservationRules.ExceedsMaxHours(hours, limits.MaxHours);
        var gapViolated = false;
        var shortfall = 0m;
        var others = await db.Reservations.AsNoTracking().Where(r => r.HouseholdId == householdId && r.ResourceId == resource.Id && r.Id != exceptReservationId
            && (r.Status == ReservationStatus.Approved || r.Status == ReservationStatus.Completed || (r.Status == ReservationStatus.Pending && r.StartAt > now)))
            .Select(r => new { r.Status, r.StartAt, r.EndAt, r.ActualStartAt, r.ActualHours }).ToListAsync(ct);
        if (limits.MinGapHours is { } gap)
        {
            foreach (var o in others)
            {
                var os = o.Status == ReservationStatus.Completed && o.ActualStartAt is { } a ? a : o.StartAt;
                var oe = o.Status == ReservationStatus.Completed && o.ActualStartAt is { } a2 && o.ActualHours is { } h ? ReservationRules.ActualEnd(a2, h) : o.EndAt;
                if (ReservationRules.ViolatesGap(start, end, os, oe, gap))
                {
                    gapViolated = true;
                    shortfall = Math.Max(shortfall, ReservationRules.GapShortfallHours(start, end, os, oe, gap));
                }
            }
        }
        var openViolated = false;
        var openCount = 0;
        if (resource.Kind == ResourceKind.Machine)
        {
            var otherOpen = others.Count(o => o.Status == ReservationStatus.Approved ? o.EndAt > now : o.Status == ReservationStatus.Pending);
            openCount = otherOpen + 1;
            openViolated = ReservationRules.ExceedsOpenLimit(otherOpen, settings.MachineMaxOpenRequests);
        }
        if (!maxViolated && !gapViolated && !openViolated) return null;
        var parts = new List<string>();
        if (maxViolated) parts.Add($"tek seferlik üst sınır {limits.MaxHours:0.##} saat");
        if (gapViolated) parts.Add($"aynı hane için iki rezervasyon arası en az {limits.MinGapHours} saat ({(limits.MinGapHours ?? 0) / 24m:0.##} gün)");
        if (openViolated) parts.Add($"aynı hane aynı makinede en çok {settings.MachineMaxOpenRequests} açık iş (bekleyen ya da onaylı) bulundurabilir");
        return new LimitViolation(maxViolated, gapViolated, openViolated, "Sınır aşılıyor: " + string.Join("; ", parts) + ".", hours, shortfall, openCount, settings.MachineMaxOpenRequests);
    }

    public static ApiException ViolationException(LimitViolation v, bool canOverride) =>
        new(v.MaxDuration ? ApiErrorCodes.ReservationMaxDuration : v.MinGap ? ApiErrorCodes.ReservationMinGap : ApiErrorCodes.ReservationOpenLimit,
            v.Message + (canOverride ? " Gerekçe yazarak aşabilirsiniz." : ""), StatusCodes.Status409Conflict)
        { Extensions = new Dictionary<string, object?> { ["canOverride"] = canOverride, ["maxDuration"] = v.MaxDuration, ["minGap"] = v.MinGap, ["openLimit"] = v.OpenLimit } };

    /// <summary>İhlalin tür ve şiddet bilgisini kayda işler (onayda eski gerekçenin geçerliliğine karar vermek için).</summary>
    public static void StampViolation(Reservation r, LimitViolation v)
    {
        r.ExceedMaxDuration = v.MaxDuration; r.ExceedMinGap = v.MinGap; r.ExceedOpenLimit = v.OpenLimit;
        r.ExceededHours = v.MaxDuration ? v.Hours : null;
        r.ExceededGapShortfallHours = v.MinGap ? v.GapShortfallHours : null;
        r.ExceededOpenCount = v.OpenLimit ? v.OpenCount : null;
    }

    public static void ClearViolation(Reservation r)
    {
        r.ExceededLimit = false; r.ExceedReason = null; r.ExceededByUserId = null; r.ExceededForSelf = false;
        r.ExceedMaxDuration = r.ExceedMinGap = r.ExceedOpenLimit = false;
        r.ExceededHours = null; r.ExceededGapShortfallHours = null; r.ExceededOpenCount = null;
    }

    /// <summary>Operatör: aktif ve Machine.Approve iznine sahip kullanıcı olmalı.</summary>
    public static async Task EnsureOperator(AppDbContext db, Guid operatorUserId, CancellationToken ct)
    {
        var ok = await OperatorQuery(db).AnyAsync(u => u.Id == operatorUserId, ct);
        if (!ok) throw new ApiException(ApiErrorCodes.OperatorRequired, "Operatör, makine onay izni olan aktif bir kullanıcı olmalı.", StatusCodes.Status400BadRequest);
    }

    public static IQueryable<MultiKoop.Api.Modules.Access.Domain.User> OperatorQuery(AppDbContext db) =>
        db.Users.AsNoTracking().Where(u => u.Status == MultiKoop.Api.Modules.Access.Domain.UserStatus.Active
            && db.UserRoles.Any(ur => ur.UserId == u.Id && db.RolePermissions.Any(rp => rp.RoleId == ur.RoleId && rp.PermissionCode == Perm.Machine.Approve)));

    public static async Task<List<ReservationDto>> ToDtos(
        AppDbContext db, ICurrentUser user, IReadOnlyList<Reservation> rows, ReservationSettingsValues settings, DateTimeOffset now, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var hIds = rows.Select(r => r.HouseholdId).Distinct().ToList();
        var households = await db.Households.AsNoTracking().Where(h => hIds.Contains(h.Id)).Select(h => new { h.Id, h.MemberNo, h.DisplayName }).ToDictionaryAsync(h => h.Id, ct);
        var responsibleUsers = await db.HouseholdResponsibles.AsNoTracking().Where(r => hIds.Contains(r.HouseholdId) && r.ValidTo == null)
            .Join(db.Users, r => r.PersonId, u => u.PersonId, (r, u) => new { r.HouseholdId, UserId = u.Id }).ToDictionaryAsync(x => x.HouseholdId, x => x.UserId, ct);
        var rIds = rows.Select(r => r.ResourceId).Concat(rows.Select(r => r.RequestedResourceId)).Distinct().ToList();
        var resources = await db.ReservationResources.AsNoTracking().Where(r => rIds.Contains(r.Id)).Select(r => new { r.Id, r.Name, r.PoolId }).ToDictionaryAsync(r => r.Id, ct);
        var pIds = resources.Values.Where(r => r.PoolId != null).Select(r => r.PoolId!.Value).Distinct().ToList();
        var pools = await db.WaterPools.AsNoTracking().Where(p => pIds.Contains(p.Id)).Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var uIds = rows.SelectMany(r => new[] { r.RequestedByUserId, r.DecidedByUserId, r.OperatorUserId, r.ExceededByUserId, r.CancelledByUserId, r.CompletedByUserId, r.NotUsedByUserId })
            .Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uIds.Contains(u.Id)).Select(u => new { u.Id, u.Person.FullName }).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        string? Name(Guid? id) => id is { } g ? names.GetValueOrDefault(g) : null;
        var me = user.UserId;

        return rows.Select(r =>
        {
            var staff = IsStaff(user, r.Kind);
            var canApprovePerm = CanApprove(user, r.Kind);
            var stale = ReservationRules.IsStalePending(r.Status, r.StartAt, now);
            var requestedByOwner = responsibleUsers.TryGetValue(r.HouseholdId, out var owner) && owner == r.RequestedByUserId;
            var cancelDecision = me is { } m
                ? ReservationRules.EvaluateCancel(r.Status, r.StartAt, now, settings.FarmerCancelHoursBefore,
                    HasOwn(user, r.Kind) && user.HouseholdId == r.HouseholdId, r.RequestedByUserId == m && user.HasPermission(RequestPerm(r.Kind)), canApprovePerm)
                : ReservationCancelDecision.NotAllowed;
            var canCancel = !stale && cancelDecision is ReservationCancelDecision.Allowed or ReservationCancelDecision.AllowedAsStaff;
            var res = resources.GetValueOrDefault(r.ResourceId);
            var requestedRes = r.RequestedResourceId != r.ResourceId ? resources.GetValueOrDefault(r.RequestedResourceId)?.Name : null;
            var started = ReservationRules.CanMarkNotUsed(r.StartAt, now);
            return new ReservationDto(r.Id, r.ClientId, r.Kind, r.ResourceId, res?.Name ?? "", res?.PoolId, res?.PoolId is { } pid ? pools.GetValueOrDefault(pid) : null,
                r.HouseholdId, households.GetValueOrDefault(r.HouseholdId)?.MemberNo ?? "", households.GetValueOrDefault(r.HouseholdId)?.DisplayName ?? "",
                r.StartAt, r.EndAt, ReservationRules.HoursOf(r.StartAt, r.EndAt), r.Status, stale,
                r.RequestedStartAt, r.RequestedEndAt, r.StartAt != r.RequestedStartAt || r.EndAt != r.RequestedEndAt, requestedRes, r.Note,
                staff || r.RequestedByUserId == me ? Name(r.RequestedByUserId) : null, r.RequestedAt, !requestedByOwner,
                staff ? Name(r.DecidedByUserId) : null, r.DecidedAt, r.DecisionNote, staff ? r.SelfApproved : null,
                r.OperatorUserId, Name(r.OperatorUserId),
                staff ? r.ExceededLimit : null, staff ? r.ExceedReason : null, staff ? Name(r.ExceededByUserId) : null, staff ? r.ExceededForSelf : null,
                staff ? r.ExceedMaxDuration : null, staff ? r.ExceedMinGap : null, staff ? r.ExceedOpenLimit : null,
                r.ExpiredAt, staff ? Name(r.CancelledByUserId) : null, r.CancelledAt, r.CancelReason,
                r.ActualStartAt, r.ActualHours, r.UnitPrice, r.ChargeAmount, staff ? Name(r.CompletedByUserId) : null, r.CompletedAt, r.CorrectionCount, r.LateEntered,
                staff ? Name(r.NotUsedByUserId) : null, r.NotUsedAt, staff ? r.NotUsedReason : null,
                canCancel, canApprovePerm && r.Status == ReservationStatus.Pending && !stale,
                canApprovePerm && r.Status == ReservationStatus.Approved && started,
                canApprovePerm && (r.Status == ReservationStatus.Approved && started || r.Status == ReservationStatus.Completed),
                canApprovePerm && r.Status == ReservationStatus.Completed,
                canApprovePerm && r.Kind == ResourceKind.Machine && r.Status == ReservationStatus.Approved);
        }).ToList();
    }
}
