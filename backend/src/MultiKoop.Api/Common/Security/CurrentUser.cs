using MultiKoop.Api.Modules.Access.Domain;

namespace MultiKoop.Api.Common.Security;

/// <summary>İsteğin sahibi kullanıcının sunucu önbelleğinden okunan yetki özeti.</summary>
/// <param name="HouseholdId">Aktif sorumlu olduğu hane (yoksa null) — "kendi hanesi" kapsamı buradan gelir.</param>
/// <param name="Permissions">Rol izinlerinin birleşimi + (hane sorumlusuysa) belgedeki "Hane" sütunu izinleri.</param>
public sealed record UserAccess(
    Guid UserId, Guid PersonId, string FullName, UserStatus Status, Guid? HouseholdId, IReadOnlySet<string> Permissions, int TokenVersion = 0);

/// <summary>Bir izin için isteğin kapsamı.</summary>
public enum AccessScope { None, Own, All }

public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    /// <summary>Aktif sorumlu olduğu hane (kendi hanesi kapsamı).</summary>
    Guid? HouseholdId { get; }
    UserAccess? Access { get; }
    bool HasPermission(string code);
    bool HasAnyPermission(params string[] codes);
    /// <summary>
    /// 👤/✅ ayrımı: tümü izni varsa All; yalnızca own izni varsa (ve hane sorumlusuysa) Own; yoksa None.
    /// </summary>
    AccessScope ScopeFor(string allCode, string ownCode);
}

public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public const string ItemKey = "multikoop.user-access";

    public UserAccess? Access => accessor.HttpContext?.Items[ItemKey] as UserAccess;
    public bool IsAuthenticated => Access is { Status: UserStatus.Active };
    public Guid? UserId => Access?.UserId;
    public Guid? HouseholdId => Access?.HouseholdId;
    public bool HasPermission(string code) => Access?.Permissions.Contains(code) ?? false;
    public bool HasAnyPermission(params string[] codes) => codes.Any(HasPermission);

    public AccessScope ScopeFor(string allCode, string ownCode) =>
        HasPermission(allCode) ? AccessScope.All
        : HasPermission(ownCode) && HouseholdId is not null ? AccessScope.Own
        : AccessScope.None;
}
