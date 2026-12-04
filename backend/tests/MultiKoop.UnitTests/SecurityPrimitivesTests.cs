using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using MultiKoop.Api.Common.Security;

namespace MultiKoop.UnitTests;

public class NationalIdTests
{
    [Theory]
    [InlineData("10000000146")]
    [InlineData("11111111110")]
    public void Valid_numbers_pass(string tc) => Assert.True(NationalId.IsValid(tc));

    [Theory]
    [InlineData("10000000147")]   // son hane yanlış
    [InlineData("10000000156")]   // 10. hane yanlış
    [InlineData("00000000000")]   // 0 ile başlar
    [InlineData("1234567890")]    // 10 hane
    [InlineData("123456789012")]  // 12 hane
    [InlineData("1000000014a")]   // rakam değil
    [InlineData("")]
    [InlineData(null)]
    public void Invalid_numbers_fail(string? tc) => Assert.False(NationalId.IsValid(tc));

    [Fact]
    public void Complete_produces_valid_numbers()
    {
        for (var i = 0; i < 200; i++)
            Assert.True(NationalId.IsValid(NationalId.Complete($"{Random.Shared.Next(1, 10)}{Random.Shared.Next(0, 100_000_000):00000000}")));
    }

    [Fact]
    public void Mask_shows_first3_and_last2() => Assert.Equal("100******46", NationalId.Mask("10000000146"));

    [Fact]
    public void Mask_of_garbage_hides_everything() => Assert.Equal("***********", NationalId.Mask("123"));
}

public class PhoneNumberTests
{
    [Theory]
    [InlineData("5551234567", "+905551234567")]
    [InlineData("05551234567", "+905551234567")]
    [InlineData("905551234567", "+905551234567")]
    [InlineData("+905551234567", "+905551234567")]
    [InlineData("+90 555 123 45 67", "+905551234567")]
    [InlineData("(0555) 123-45-67", "+905551234567")]
    [InlineData(" 0555 123 45 67 ", "+905551234567")]
    public void Accepted_formats_normalize_to_e164(string input, string expected)
    {
        Assert.True(PhoneNumber.TryNormalize(input, out var n));
        Assert.Equal(expected, n);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("02121234567")]      // sabit hat
    [InlineData("4551234567")]       // 5 ile başlamıyor
    [InlineData("555123456")]        // kısa
    [InlineData("55512345678")]      // uzun
    [InlineData("+445551234567")]    // yabancı
    [InlineData("0555abc4567")]
    [InlineData("5551234567+")]
    public void Rejected_inputs(string? input) => Assert.False(PhoneNumber.TryNormalize(input, out _));

    [Fact]
    public void Same_number_in_different_formats_is_same_normalized_value()
    {
        PhoneNumber.TryNormalize("0555 123 45 67", out var a);
        PhoneNumber.TryNormalize("+90 (555) 123-4567", out var b);
        Assert.Equal(a, b);
    }
}

public class NationalIdProtectorTests
{
    private static string Key(char c) => Convert.ToBase64String(Enumerable.Repeat((byte)c, 32).ToArray());

    private static NationalIdProtector Create(byte version = 1, char enc = 'a', char hash = 'h', Dictionary<string, string>? retired = null) =>
        new(Options.Create(new NationalIdOptions { EncryptionKey = Key(enc), HashKey = Key(hash), KeyVersion = version, RetiredKeys = retired ?? [] }));

    [Fact]
    public void Encrypt_decrypt_roundtrip_and_nondeterministic()
    {
        var p = Create();
        var a = p.Encrypt("10000000146");
        var b = p.Encrypt("10000000146");
        Assert.NotEqual(a, b);
        Assert.DoesNotContain("10000000146", a);
        Assert.Equal("10000000146", p.Decrypt(a));
    }

    [Fact]
    public void Hash_is_deterministic_keyed_and_independent_of_plain_text_length()
    {
        var p = Create();
        Assert.Equal(p.Hash("10000000146"), p.Hash("10000000146"));
        Assert.NotEqual(p.Hash("10000000146"), p.Hash("11111111110"));
        Assert.NotEqual(p.Hash("10000000146"), Create(hash: 'x').Hash("10000000146"));
        Assert.Equal(64, p.Hash("10000000146").Length);
    }

    [Fact]
    public void Tampered_ciphertext_is_rejected()
    {
        var p = Create();
        var data = Convert.FromBase64String(p.Encrypt("10000000146"));
        data[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => p.Decrypt(Convert.ToBase64String(data)));
    }

    [Fact]
    public void Key_version_is_stored_and_old_data_decrypts_after_rotation()
    {
        var oldData = Create(version: 1, enc: 'a').Encrypt("10000000146");
        Assert.Equal(1, Convert.FromBase64String(oldData)[0]);

        var rotated = Create(version: 2, enc: 'b', retired: new() { ["1"] = Key('a') });
        Assert.Equal("10000000146", rotated.Decrypt(oldData));
        Assert.Equal(2, Convert.FromBase64String(rotated.Encrypt("10000000146"))[0]);

        var noRetired = Create(version: 2, enc: 'b');
        var ex = Assert.Throws<InvalidOperationException>(() => noRetired.Decrypt(oldData)); // açılışta/ilk kullanımda net mesaj, 500 değil
        Assert.Contains("RetiredKeys", ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-base64!")]
    [InlineData("AAAA")] // 3 bayt
    public void Missing_or_malformed_keys_fail_clearly(string? key)
    {
        var p = new NationalIdProtector(Options.Create(new NationalIdOptions { EncryptionKey = key, HashKey = Key('h') }));
        var ex = Assert.Throws<InvalidOperationException>(() => p.Encrypt("10000000146"));
        Assert.Contains("NationalId:EncryptionKey", ex.Message);
    }
}
