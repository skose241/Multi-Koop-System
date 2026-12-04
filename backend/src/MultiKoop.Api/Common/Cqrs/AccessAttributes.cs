using System.Collections.Concurrent;
using System.Reflection;

namespace MultiKoop.Api.Common.Cqrs;

/// <summary>
/// Komut/sorgunun gerektirdiği izin(ler): listedekilerden BİRİ yeterlidir (örn. "tümü" ya da "kendi hanesi" izni).
/// Kapsam ayrımını (👤/✅) handler, <c>ICurrentUser.ScopeFor</c> ile uygular. Rol adıyla kontrol yapılmaz.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class RequirePermissionAttribute(params string[] anyOf) : Attribute
{
    public IReadOnlyList<string> AnyOf { get; } = anyOf;
}

/// <summary>Giriş yapmış herhangi bir kullanıcı yeterli (belirli izin gerekmez; örn. "ben kimim").</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class AuthenticatedOnlyAttribute : Attribute;

/// <summary>Anonim erişime açık (örn. sağlık kontrolü, giriş akışları). Bilinçli bir işaret olmalıdır.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class AnonymousAccessAttribute : Attribute;

public enum AccessKind { Undeclared, Anonymous, AuthenticatedOnly, Permission }

public sealed record AccessRequirement(AccessKind Kind, IReadOnlyList<string> AnyOf);

/// <summary>İstek tipinin yetki bildirimini okur. Bildirim yoksa <see cref="AccessKind.Undeclared"/> (varsayılan: reddet).</summary>
public static class AccessRequirements
{
    private static readonly ConcurrentDictionary<Type, AccessRequirement> Cache = new();

    public static AccessRequirement For(Type requestType) => Cache.GetOrAdd(requestType, static t =>
    {
        if (t.GetCustomAttribute<AnonymousAccessAttribute>(false) is not null) return new(AccessKind.Anonymous, []);
        if (t.GetCustomAttribute<AuthenticatedOnlyAttribute>(false) is not null) return new(AccessKind.AuthenticatedOnly, []);
        if (t.GetCustomAttribute<RequirePermissionAttribute>(false) is { } p) return new(AccessKind.Permission, p.AnyOf);
        return new(AccessKind.Undeclared, []);
    });
}

/// <summary>Komut, işlemin hangi hane adına yapıldığını bildirir (audit "kim adına" alanı).</summary>
public interface IOnBehalfOfHousehold
{
    Guid? OnBehalfOfHouseholdId { get; }
}
