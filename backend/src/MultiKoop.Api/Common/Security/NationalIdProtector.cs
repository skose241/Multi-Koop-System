using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace MultiKoop.Api.Common.Security;

/// <summary>
/// <c>NationalId</c> yapılandırması. EncryptionKey/HashKey: base64, 32 bayt. KeyVersion: geçerli şifreleme anahtarının sürümü;
/// RetiredKeys: eski sürüm -> anahtar (eski veriyi çözmek için; rotasyon).
/// </summary>
public sealed class NationalIdOptions
{
    public const string Section = "NationalId";
    public string? EncryptionKey { get; set; }
    public string? HashKey { get; set; }
    public byte KeyVersion { get; set; } = 1;
    public Dictionary<string, string> RetiredKeys { get; set; } = [];
}

public interface INationalIdProtector
{
    /// <summary>AES-GCM ile şifreler: base64( sürüm[1] | nonce[12] | tag[16] | şifreli metin ).</summary>
    string Encrypt(string nationalId);
    string Decrypt(string protectedValue);
    /// <summary>Arama özeti: HMAC-SHA256, küçük harf hex (64). Şifreleme anahtarından bağımsız anahtar.</summary>
    string Hash(string nationalId);
}

public sealed class NationalIdProtector(IOptions<NationalIdOptions> options) : INationalIdProtector
{
    private const int NonceSize = 12, TagSize = 16;
    private readonly Lazy<State> _state = new(() => State.Create(options.Value));

    public string Encrypt(string nationalId)
    {
        var s = _state.Value;
        var plain = Encoding.UTF8.GetBytes(nationalId);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using (var gcm = new AesGcm(s.Keys[s.CurrentVersion], TagSize))
            gcm.Encrypt(nonce, plain, cipher, tag, new byte[] { s.CurrentVersion }); // sürüm, ilişkili veri olarak doğrulanır
        var result = new byte[1 + NonceSize + TagSize + cipher.Length];
        result[0] = s.CurrentVersion;
        nonce.CopyTo(result, 1);
        tag.CopyTo(result, 1 + NonceSize);
        cipher.CopyTo(result, 1 + NonceSize + TagSize);
        return Convert.ToBase64String(result);
    }

    public string Decrypt(string protectedValue)
    {
        var s = _state.Value;
        var data = Convert.FromBase64String(protectedValue);
        if (data.Length < 1 + NonceSize + TagSize) throw new CryptographicException("Geçersiz şifreli veri.");
        var version = data[0];
        if (!s.Keys.TryGetValue(version, out var key))
            throw new CryptographicException($"{version} sürümlü anahtar yapılandırmada yok.");
        var cipher = data.AsSpan(1 + NonceSize + TagSize);
        var plain = new byte[cipher.Length];
        using var gcm = new AesGcm(key, TagSize);
        gcm.Decrypt(data.AsSpan(1, NonceSize), cipher, data.AsSpan(1 + NonceSize, TagSize), plain, new byte[] { version });
        return Encoding.UTF8.GetString(plain);
    }

    public string Hash(string nationalId) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(_state.Value.HashKey, Encoding.UTF8.GetBytes(nationalId)));

    private sealed record State(Dictionary<byte, byte[]> Keys, byte CurrentVersion, byte[] HashKey)
    {
        public static State Create(NationalIdOptions o)
        {
            var keys = new Dictionary<byte, byte[]> { [o.KeyVersion] = Decode(o.EncryptionKey, "NationalId:EncryptionKey") };
            foreach (var (ver, value) in o.RetiredKeys)
            {
                if (!byte.TryParse(ver, out var version) || version == 0)
                    throw new InvalidOperationException($"'NationalId:RetiredKeys:{ver}' anahtar adı 1-255 arası bir sürüm numarası olmalı.");
                if (version == o.KeyVersion)
                    throw new InvalidOperationException($"'NationalId:RetiredKeys:{ver}' geçerli şifreleme sürümüyle ({o.KeyVersion}) aynı olamaz.");
                keys[version] = Decode(value, $"NationalId:RetiredKeys:{ver}");
            }

            // Eski sürümle şifrelenmiş veri varsa çözülebilmeli: KeyVersion artınca önceki TÜM sürümler RetiredKeys'te olmalı.
            // Aksi hâlde hata Decrypt sırasında (500) çıkardı; burada açılışta (veya ilk kullanımda) net mesajla durur.
            var missing = Enumerable.Range(1, o.KeyVersion - 1).Where(v => !keys.ContainsKey((byte)v)).ToList();
            if (missing.Count > 0)
                throw new InvalidOperationException(
                    $"'NationalId:KeyVersion' {o.KeyVersion} ama eski anahtar sürümleri tanımlı değil: {string.Join(", ", missing)}. " +
                    "Eski anahtarları 'NationalId:RetiredKeys:<sürüm>' olarak ekleyin (aksi hâlde eski TC verisi çözülemez).");

            var hashKey = Decode(o.HashKey, "NationalId:HashKey");
            if (keys.Values.Any(k => k.AsSpan().SequenceEqual(hashKey)))
                throw new InvalidOperationException(
                    "'NationalId:HashKey' şifreleme anahtarlarından (geçerli ya da eski) farklı olmalı: aynı anahtarı iki amaçla kullanmayın.");
            return new State(keys, o.KeyVersion, hashKey);
        }

        private static byte[] Decode(string? b64, string name)
        {
            if (string.IsNullOrWhiteSpace(b64)) throw new InvalidOperationException($"'{name}' yapılandırması tanımlı değil.");
            byte[] bytes;
            try { bytes = Convert.FromBase64String(b64); }
            catch (FormatException) { throw new InvalidOperationException($"'{name}' base64 olmalı."); }
            if (bytes.Length != 32) throw new InvalidOperationException($"'{name}' 32 bayt (base64) olmalı.");
            return bytes;
        }
    }
}
