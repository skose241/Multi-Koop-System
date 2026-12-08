using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Access.Services;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Modules.Households.Features;

internal static class MemberNos
{
    public const string Pattern = "^[A-Za-z0-9._-]{1,32}$";
    public static string Normalize(string value) => value.Trim().ToUpperInvariant();
}

// ---- Oluşturma ----
[RequirePermission(Perm.Households.Manage)]
public sealed record CreateHouseholdCommand(
    string MemberNo, string DisplayName, NotificationChannel NotificationChannel, ResponsibleInput Responsible)
    : ICommand<HouseholdIdResult>;

public sealed class CreateHouseholdValidator : AbstractValidator<CreateHouseholdCommand>
{
    public CreateHouseholdValidator()
    {
        RuleFor(x => x.MemberNo).NotEmpty().WithMessage("Üye numarası zorunludur.")
            .Matches(MemberNos.Pattern).WithMessage("Üye numarası harf, rakam ve - _ . içerebilir (en fazla 32 karakter).");
        RuleFor(x => x.DisplayName).ValidFullName();
        RuleFor(x => x.Responsible).NotNull().WithMessage("Sorumlu kişi zorunludur.").SetValidator(new ResponsibleInputValidator());
    }
}

internal sealed class CreateHouseholdHandler(
    AppDbContext db, IPersonRegistry registry, IPermissionCache cache, IPostCommitActions postCommit, IAuditContext audit, TimeProvider time)
    : ICommandHandler<CreateHouseholdCommand, HouseholdIdResult>
{
    public async Task<HouseholdIdResult> Handle(CreateHouseholdCommand c, CancellationToken ct)
    {
        var memberNo = MemberNos.Normalize(c.MemberNo);
        if (await db.Households.AnyAsync(h => h.MemberNo == memberNo, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu üye numarası zaten kayıtlı.", StatusCodes.Status409Conflict);

        var person = await registry.FindOrCreate(c.Responsible.FullName, c.Responsible.NationalId, c.Responsible.Phone, ct);
        if (await db.HouseholdResponsibles.AnyAsync(r => r.PersonId == person.Id && r.ValidTo == null, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu kişi başka bir hanenin sorumlusu.", StatusCodes.Status409Conflict);

        var now = time.GetUtcNow();
        var household = new Household
        {
            Id = Guid.CreateVersion7(), MemberNo = memberNo, DisplayName = c.DisplayName.Trim(),
            Status = HouseholdStatus.Active, NotificationChannel = c.NotificationChannel, CreatedAt = now,
        };
        db.Households.Add(household);
        db.HouseholdResponsibles.Add(new HouseholdResponsible { Id = Guid.CreateVersion7(), HouseholdId = household.Id, PersonId = person.Id, ValidFrom = now });
        await registry.EnsureUser(person, ct);
        await db.SaveChangesAsync(ct);

        audit.OnBehalfOfHouseholdId = household.Id;
        var personId = person.Id;
        postCommit.Add(token => cache.InvalidatePerson(personId, token));
        return new HouseholdIdResult(household.Id);
    }
}

// ---- Düzenleme ----
[RequirePermission(Perm.Households.Manage)]
public sealed record UpdateHouseholdCommand(Guid Id, string DisplayName) : ICommand<HouseholdIdResult>, IOnBehalfOfHousehold
{
    Guid? IOnBehalfOfHousehold.OnBehalfOfHouseholdId => Id;
}

public sealed class UpdateHouseholdValidator : AbstractValidator<UpdateHouseholdCommand>
{
    public UpdateHouseholdValidator() => RuleFor(x => x.DisplayName).ValidFullName();
}

internal sealed class UpdateHouseholdHandler(AppDbContext db) : ICommandHandler<UpdateHouseholdCommand, HouseholdIdResult>
{
    public async Task<HouseholdIdResult> Handle(UpdateHouseholdCommand c, CancellationToken ct)
    {
        var household = await db.Households.FirstOrDefaultAsync(h => h.Id == c.Id, ct) ?? throw HouseholdAccess.NotFound();
        household.DisplayName = c.DisplayName.Trim();
        await db.SaveChangesAsync(ct);
        return new HouseholdIdResult(household.Id);
    }
}

// ---- Pasifleştirme / aktifleştirme ----
[RequirePermission(Perm.Households.Deactivate)]
public sealed record SetHouseholdStatusCommand(Guid Id, HouseholdStatus Status) : ICommand<HouseholdIdResult>, IOnBehalfOfHousehold
{
    Guid? IOnBehalfOfHousehold.OnBehalfOfHouseholdId => Id;
}

internal sealed class SetHouseholdStatusHandler(AppDbContext db) : ICommandHandler<SetHouseholdStatusCommand, HouseholdIdResult>
{
    public async Task<HouseholdIdResult> Handle(SetHouseholdStatusCommand c, CancellationToken ct)
    {
        var household = await db.Households.FirstOrDefaultAsync(h => h.Id == c.Id, ct) ?? throw HouseholdAccess.NotFound();
        household.Status = c.Status;
        await db.SaveChangesAsync(ct);
        return new HouseholdIdResult(household.Id);
    }
}

// ---- Bildirim kanalı (👤 kendi hanesi ya da yetkili personel) ----
[RequirePermission(Perm.Households.ChangeChannel, Perm.Households.ChangeChannelOwn)]
public sealed record ChangeNotificationChannelCommand(Guid Id, NotificationChannel Channel) : ICommand<HouseholdIdResult>, IOnBehalfOfHousehold
{
    Guid? IOnBehalfOfHousehold.OnBehalfOfHouseholdId => Id;
}

internal sealed class ChangeNotificationChannelHandler(AppDbContext db, ICurrentUser user)
    : ICommandHandler<ChangeNotificationChannelCommand, HouseholdIdResult>
{
    public async Task<HouseholdIdResult> Handle(ChangeNotificationChannelCommand c, CancellationToken ct)
    {
        var scope = user.ScopeFor(Perm.Households.ChangeChannel, Perm.Households.ChangeChannelOwn);
        if (scope == AccessScope.None || (scope == AccessScope.Own && c.Id != user.HouseholdId))
            throw HouseholdAccess.NotFound();
        var household = await db.Households.FirstOrDefaultAsync(h => h.Id == c.Id, ct) ?? throw HouseholdAccess.NotFound();
        household.NotificationChannel = c.Channel;
        await db.SaveChangesAsync(ct);
        return new HouseholdIdResult(household.Id);
    }
}

// ---- Sorumlu değişimi ----
[RequirePermission(Perm.Households.Manage)]
public sealed record ChangeResponsibleCommand(Guid HouseholdId, ResponsibleInput NewResponsible)
    : ICommand<ChangeResponsibleResult>, IOnBehalfOfHousehold
{
    Guid? IOnBehalfOfHousehold.OnBehalfOfHouseholdId => HouseholdId;
}

public sealed class ChangeResponsibleValidator : AbstractValidator<ChangeResponsibleCommand>
{
    public ChangeResponsibleValidator() =>
        RuleFor(x => x.NewResponsible).NotNull().WithMessage("Yeni sorumlu zorunludur.").SetValidator(new ResponsibleInputValidator());
}

internal sealed class ChangeResponsibleHandler(
    AppDbContext db, IPersonRegistry registry, IPermissionCache cache, IPostCommitActions postCommit, TimeProvider time,
    Modules.Auth.Services.SessionService sessions)
    : ICommandHandler<ChangeResponsibleCommand, ChangeResponsibleResult>
{
    public async Task<ChangeResponsibleResult> Handle(ChangeResponsibleCommand c, CancellationToken ct)
    {
        var household = await db.Households.FirstOrDefaultAsync(h => h.Id == c.HouseholdId, ct) ?? throw HouseholdAccess.NotFound();
        var current = await db.HouseholdResponsibles.FirstOrDefaultAsync(r => r.HouseholdId == household.Id && r.ValidTo == null, ct);

        var newPerson = await registry.FindOrCreate(c.NewResponsible.FullName, c.NewResponsible.NationalId, c.NewResponsible.Phone, ct);
        if (current is not null && current.PersonId == newPerson.Id)
            throw new ApiException(ApiErrorCodes.Conflict, "Bu kişi zaten hanenin sorumlusu.", StatusCodes.Status409Conflict);
        if (await db.HouseholdResponsibles.AnyAsync(r => r.PersonId == newPerson.Id && r.ValidTo == null, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu kişi başka bir hanenin sorumlusu.", StatusCodes.Status409Conflict);

        await registry.EnsureUser(newPerson, ct); // pasif kullanıcı: 409 (yeniden açma yalnızca ReactivateUser ile)
        // Kişi zaten kayıtlıysa sistemdeki ad korunur (ad bu yoldan değiştirilemez); girilen ad farklıysa yanıtta işaretlenir.
        var nameKept = !string.Equals(newPerson.FullName.Trim(), c.NewResponsible.FullName.Trim(), StringComparison.InvariantCultureIgnoreCase);

        var now = time.GetUtcNow();
        var oldPersonId = current?.PersonId;
        if (current is not null)
        {
            // Önce eski sorumluluk kapatılır (tek aktif sorumlu kısıtı için ayrı kayıt adımı).
            current.ValidTo = now;
            await db.SaveChangesAsync(ct);

            // Eski sorumlunun kullanıcısı, başka rolü yoksa pasifleşir (geçmiş kayıtlar korunur).
            var oldUser = await db.Users.FirstOrDefaultAsync(u => u.PersonId == current.PersonId, ct);
            if (oldUser is not null && oldUser.Status != UserStatus.Inactive
                && !await db.UserRoles.AnyAsync(r => r.UserId == oldUser.Id, ct))
                oldUser.Status = UserStatus.Inactive;
            // Eski sorumlunun PIN'i geçersiz, tüm oturumları ve cihaz tanımaları iptal (yeni sorumlu ilk girişi OTP ile yapar).
            if (oldUser is not null) await sessions.RevokeAll(oldUser, clearPin: true, "responsible_changed", ct);
        }

        db.HouseholdResponsibles.Add(new HouseholdResponsible
        { Id = Guid.CreateVersion7(), HouseholdId = household.Id, PersonId = newPerson.Id, ValidFrom = now });
        await db.SaveChangesAsync(ct);

        var newPersonId = newPerson.Id;
        postCommit.Add(async token =>
        {
            if (oldPersonId is { } old) await cache.InvalidatePerson(old, token);
            await cache.InvalidatePerson(newPersonId, token);
        });
        return new ChangeResponsibleResult(household.Id, nameKept);
    }
}
