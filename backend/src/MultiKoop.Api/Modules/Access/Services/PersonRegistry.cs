using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Auditing;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;

namespace MultiKoop.Api.Modules.Access.Services;

/// <summary>Ortak FluentValidation kuralları (TC, telefon).</summary>
public static class ValidationRules
{
    public static IRuleBuilderOptions<T, string?> ValidNationalId<T>(this IRuleBuilder<T, string?> rule) =>
        rule.NotEmpty().WithMessage("TC kimlik numarası zorunludur.")
            .Must(NationalId.IsValid).WithMessage("TC kimlik numarası geçersiz.");

    public static IRuleBuilderOptions<T, string?> ValidPhone<T>(this IRuleBuilder<T, string?> rule) =>
        rule.NotEmpty().WithMessage("Telefon zorunludur.")
            .Must(p => PhoneNumber.TryNormalize(p, out _)).WithMessage("Geçerli bir cep telefonu girin (5XX XXX XX XX).");

    public static IRuleBuilderOptions<T, string?> ValidFullName<T>(this IRuleBuilder<T, string?> rule) =>
        rule.NotEmpty().WithMessage("Ad soyad zorunludur.").MaximumLength(150).WithMessage("Ad soyad en fazla 150 karakter olabilir.");
}

/// <summary>Kişi ve kullanıcı oluşturma/bulma kuralları (TC şifreleme, tekillik). SaveChanges çağırmaz.</summary>
public interface IPersonRegistry
{
    /// <summary>
    /// TC ile kişiyi bulur; yoksa oluşturur. Kayıtlı kişinin telefonu farklıysa ya da yeni kişinin telefonu başkasındaysa 409
    /// (telefon/ad bu yoldan değiştirilemez: hesap ele geçirme riski).
    /// </summary>
    Task<Person> FindOrCreate(string fullName, string nationalId, string phone, CancellationToken ct);

    /// <summary>Kişinin kullanıcısını döner; yoksa "aktive edilmemiş" olarak açar. Kullanıcı PASİFSE 409 (conflict): yeniden açma yalnızca ReactivateUser ile.</summary>
    Task<User> EnsureUser(Person person, CancellationToken ct);
}

public sealed class PersonRegistry(AppDbContext db, INationalIdProtector protector, TimeProvider time) : IPersonRegistry
{
    public static ApiException InactiveUser() => new(ApiErrorCodes.Conflict,
        "Bu kişinin kullanıcı hesabı pasif. Önce kullanıcı yönetiminden hesabı yeniden aktifleştirin; hane sorumlusu atama, personel açma ve Excel aktarımı pasif hesabı açmaz.",
        StatusCodes.Status409Conflict);

    public async Task<Person> FindOrCreate(string fullName, string nationalId, string phone, CancellationToken ct)
    {
        if (!PhoneNumber.TryNormalize(phone, out var normalized))
            throw new ApiException(ApiErrorCodes.BadRequest, "Geçerli bir cep telefonu girin.");
        var hash = protector.Hash(nationalId);

        var person = await db.Persons.FirstOrDefaultAsync(p => p.NationalIdHash == hash, ct);
        if (person is not null)
        {
            if (person.Phone != normalized)
                throw new ApiException(ApiErrorCodes.Conflict,
                    "Bu TC kimlik numarası için kayıtlı telefon farklı. Telefon bu işlemle değiştirilemez.", StatusCodes.Status409Conflict);
            return person;
        }

        if (await db.Persons.AnyAsync(p => p.Phone == normalized, ct))
            throw new ApiException(ApiErrorCodes.Conflict, "Bu telefon numarası başka bir kişiye kayıtlı.", StatusCodes.Status409Conflict);

        person = new Person
        {
            Id = Guid.CreateVersion7(),
            FullName = fullName.Trim(),
            NationalIdEncrypted = protector.Encrypt(nationalId),
            NationalIdHash = hash,
            Phone = normalized,
            CreatedAt = time.GetUtcNow(),
        };
        db.Persons.Add(person);
        return person;
    }

    public async Task<User> EnsureUser(Person person, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.PersonId == person.Id, ct);
        if (user is null)
        {
            user = new User { Id = Guid.CreateVersion7(), PersonId = person.Id, Person = person, Status = UserStatus.NotActivated, CreatedAt = time.GetUtcNow() };
            db.Users.Add(user);
        }
        else if (user.Status == UserStatus.Inactive)
        {
            // Pasif hesap dolaylı yollarla (hane sorumlusu yapma, Excel, personel açma) açılmaz; yalnızca açık "yeniden aktifleştir" işlemiyle.
            throw InactiveUser();
        }
        return user;
    }
}
