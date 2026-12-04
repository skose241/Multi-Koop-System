using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Permissions;
using MultiKoop.Api.Modules.Access.Services;
using MultiKoop.Api.Modules.Households.Domain;

namespace MultiKoop.Api.Modules.Households.Features;

/// <summary>Sorumlu kişi bilgisi (TC maskeli). Telefon yalnızca yetkili rollere ve kendi hanesine gösterilir.</summary>
public sealed record ResponsibleDto(Guid PersonId, string FullName, string MaskedNationalId, string Phone);

/// <summary>Basit görünümde (¹ dipnotu) yalnızca ad + üye no (+ durum) vardır; kanal ve sorumlu null gelir.</summary>
public sealed record HouseholdDto(
    Guid Id, string MemberNo, string DisplayName, HouseholdStatus Status,
    NotificationChannel? NotificationChannel, ResponsibleDto? Responsible);

public sealed record ResponsibleHistoryDto(Guid PersonId, string FullName, string MaskedNationalId, DateTimeOffset ValidFrom, DateTimeOffset? ValidTo);

public sealed record HouseholdDetailDto(HouseholdDto Household, IReadOnlyList<ResponsibleHistoryDto>? ResponsibleHistory);

public sealed record HouseholdIdResult(Guid Id);

/// <param name="ExistingNameKept">Doğruysa: kişi (TC + telefon eşleşti) zaten kayıtlıydı ve sistemdeki ad girilenden farklıydı; sistemdeki ad korundu
/// (ad bu yoldan değiştirilemez: hesap ele geçirme riski). İstemci kullanıcıyı bilgilendirmelidir; yanıt kişisel veri taşımaz.</param>
public sealed record ChangeResponsibleResult(Guid Id, bool ExistingNameKept);

/// <summary>Sorumlu kişi girdisi (TC gövdede taşınır; URL'de asla).</summary>
public sealed record ResponsibleInput(string FullName, string NationalId, string Phone);

public sealed class ResponsibleInputValidator : AbstractValidator<ResponsibleInput>
{
    public ResponsibleInputValidator()
    {
        RuleFor(x => x.FullName).ValidFullName();
        RuleFor(x => x.NationalId).ValidNationalId();
        RuleFor(x => x.Phone).ValidPhone();
    }
}

public enum HouseholdVisibility { None, Basic, Own, Full }

internal static class HouseholdAccess
{
    /// <summary>Kullanıcının bu hane verisini hangi ayrıntıda görebildiği: tüm bilgi, yalnızca ad+üye no, yalnızca kendi hanesi.</summary>
    public static HouseholdVisibility VisibilityFor(ICurrentUser user)
    {
        if (user.HasPermission(Perm.Households.View)) return HouseholdVisibility.Full;
        if (user.HasPermission(Perm.Households.ViewBasic)) return HouseholdVisibility.Basic;
        if (user.HasPermission(Perm.Households.ViewOwn) && user.HouseholdId is not null) return HouseholdVisibility.Own;
        return HouseholdVisibility.None;
    }

    public static ApiException NotFound() =>
        new(ApiErrorCodes.NotFound, "Hane bulunamadı.", StatusCodes.Status404NotFound);

    public static async Task<List<HouseholdDto>> Project(
        AppDbContext db, INationalIdProtector protector, List<Household> households, HouseholdVisibility visibility, CancellationToken ct)
    {
        var withResponsible = visibility is HouseholdVisibility.Full or HouseholdVisibility.Own;
        var ids = households.Select(h => h.Id).ToList();
        var responsibles = withResponsible
            ? await db.HouseholdResponsibles.AsNoTracking().Include(r => r.Person)
                .Where(r => ids.Contains(r.HouseholdId) && r.ValidTo == null).ToDictionaryAsync(r => r.HouseholdId, ct)
            : [];
        return households.Select(h =>
        {
            ResponsibleDto? resp = responsibles.TryGetValue(h.Id, out var r)
                ? new ResponsibleDto(r.PersonId, r.Person.FullName, NationalId.Mask(protector.Decrypt(r.Person.NationalIdEncrypted)), r.Person.Phone)
                : null;
            return new HouseholdDto(h.Id, h.MemberNo, h.DisplayName, h.Status,
                visibility == HouseholdVisibility.Basic ? null : h.NotificationChannel, resp);
        }).ToList();
    }
}
