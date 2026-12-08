using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Auth.Domain;

namespace MultiKoop.Api.Modules.Auth.Features;

public sealed record OtpQuotaResetResult(Guid HouseholdId, DateTimeOffset ResetAt);

/// <summary>
/// Hanenin aktif sorumlusunun günlük OTP SMS kotasını sıfırlar (muhasebe: ilk dağıtımda/telefon sorunlarında kullanıcıyı kurtarmak için).
/// Gönderim kaydı (<c>sms_log</c>) silinmez; kota yalnızca sıfırlamadan sonra gönderilenleri sayar. Ayrıca o kişinin OTP doğrulama
/// (yanlış kod) kilitleri kaldırılır. Audit kaydı oluşur: kim, hangi hane adına.
/// </summary>
[RequirePermission(Perm.Households.OtpQuotaReset)]
public sealed record ResetOtpQuotaCommand(Guid HouseholdId) : ICommand<OtpQuotaResetResult>, IOnBehalfOfHousehold
{
    Guid? IOnBehalfOfHousehold.OnBehalfOfHouseholdId => HouseholdId;
}

internal sealed class ResetOtpQuotaHandler(
    AppDbContext db, INationalIdProtector protector, ICurrentUser me, IAuditContext audit, TimeProvider time)
    : ICommandHandler<ResetOtpQuotaCommand, OtpQuotaResetResult>
{
    public async Task<OtpQuotaResetResult> Handle(ResetOtpQuotaCommand c, CancellationToken ct)
    {
        var responsible = await db.HouseholdResponsibles.Include(r => r.Person)
            .FirstOrDefaultAsync(r => r.HouseholdId == c.HouseholdId && r.ValidTo == null, ct)
            ?? throw new ApiException(ApiErrorCodes.NotFound, "Hane ya da hanenin sorumlusu bulunamadı.", StatusCodes.Status404NotFound);
        var person = responsible.Person;
        var now = time.GetUtcNow();

        db.OtpQuotaResets.Add(new OtpQuotaReset
        {
            Id = Guid.CreateVersion7(), PersonId = person.Id, PhoneHash = protector.Hash("phone:" + person.Phone), ResetAt = now, ByUserId = me.UserId,
        });
        // Yanlış kod nedeniyle takılan OTP doğrulama kilitleri de kalksın (kişi yeni kod alıp deneyebilsin).
        foreach (var l in await db.LoginLocks.Where(l => l.TcHash == person.NationalIdHash && l.Scope == LockScope.OtpIpPair && l.LockedUntil > now).ToListAsync(ct))
            l.LockedUntil = now;
        // Kilit kararı pencere sayımına da dayandığından o kişinin OTP yanlış deneme kayıtları da silinir (denetim izi audit'tedir).
        db.LoginFailures.RemoveRange(await db.LoginFailures.Where(f => f.TcHash == person.NationalIdHash && f.Kind == AttemptKind.Otp).ToListAsync(ct));

        var targetUser = await db.Users.Where(u => u.PersonId == person.Id).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
        audit.Details = new AuditDetails { TargetUserId = targetUser, Summary = "Günlük OTP SMS kotası sıfırlandı (personel işlemi)." };
        await db.SaveChangesAsync(ct);
        return new OtpQuotaResetResult(c.HouseholdId, now);
    }
}
