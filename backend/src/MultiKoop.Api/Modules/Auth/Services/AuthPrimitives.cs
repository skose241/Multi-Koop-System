using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Access.Domain;

namespace MultiKoop.Api.Modules.Auth.Services;

public static class AuthCrypto
{
    /// <summary>256 bit rastgele, URL-güvenli belirteç (refresh / cihaz). Yalnızca özeti saklanır.</summary>
    public static string NewToken() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>Yüksek entropili belirteçler için SHA-256 (küçük harf hex). Düşük entropili değerler (OTP, IP) için HMAC kullanılır.</summary>
    public static string Sha256(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Hex özetinden advisory kilit anahtarı (RoleMutations anahtarlarıyla çakışmayan alan).</summary>
    public static long LockKey(string hex) => BitConverter.ToInt64(Convert.FromHexString(hex[..16])) | 0x4000_0000_0000_0000L;

    public static long LockKey(Guid id) => BitConverter.ToInt64(id.ToByteArray(), 0) ^ BitConverter.ToInt64(id.ToByteArray(), 8) | 0x2000_0000_0000_0000L;

    public static bool FixedTimeEquals(string a, string b) =>
        a.Length == b.Length && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}

/// <summary>
/// PIN saklama: PIN önce sunucu HMAC anahtarıyla (kullanıcıya özel) mühürlenir, sonra Identity <see cref="PasswordHasher{TUser}"/> ile
/// özetlenir. Böylece veritabanı sızsa bile 1 milyonluk PIN uzayı sunucu anahtarı olmadan çevrimdışı denenemez.
/// </summary>
public interface IPinHasher
{
    string Hash(Guid userId, string pin);
    /// <summary>Özet yoksa (kullanıcı yok/PIN geçersiz) da aynı maliyette sahte doğrulama yapılır (zamanlama ayırt edilemesin) ve false döner.</summary>
    bool Verify(Guid userId, string? hash, string pin);
}

public sealed class PinHasher(INationalIdProtector protector) : IPinHasher
{
    private static readonly PasswordHasher<User> Hasher = new();
    private readonly Lazy<string> _dummy = new(() => Hasher.HashPassword(null!, "dummy-pin-for-timing"));

    private string Seal(Guid userId, string pin) => protector.Hash($"pin:{userId:N}:{pin}");

    public string Hash(Guid userId, string pin) => Hasher.HashPassword(null!, Seal(userId, pin));

    public bool Verify(Guid userId, string? hash, string pin)
    {
        if (hash is null)
        {
            Hasher.VerifyHashedPassword(null!, _dummy.Value, Seal(userId, pin));
            return false;
        }
        return Hasher.VerifyHashedPassword(null!, hash, Seal(userId, pin)) != PasswordVerificationResult.Failed;
    }
}
