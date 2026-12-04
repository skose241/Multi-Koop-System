namespace MultiKoop.Api.Common.Security;

/// <summary>T.C. kimlik numarası: biçim, resmi kontrol haneleri algoritması, maskeleme. Hiçbir değer loglanmaz.</summary>
public static class NationalId
{
    public const int Length = 11;

    /// <summary>Yalnızca 11 rakam ve ilk hane 0 değil mi (kontrol hanesi hesaplanmaz).</summary>
    public static bool HasValidFormat(string? value) =>
        value is { Length: Length } && value[0] != '0' && value.All(char.IsAsciiDigit);

    /// <summary>Biçim + resmi algoritma: d10 = ((d1+d3+d5+d7+d9)*7 - (d2+d4+d6+d8)) mod 10; d11 = (d1..d10 toplamı) mod 10.</summary>
    public static bool IsValid(string? value)
    {
        if (!HasValidFormat(value)) return false;
        var d = value!.Select(c => c - '0').ToArray();
        var odd = d[0] + d[2] + d[4] + d[6] + d[8];
        var even = d[1] + d[3] + d[5] + d[7];
        var tenth = (((odd * 7) - even) % 10 + 10) % 10;
        if (tenth != d[9]) return false;
        return d.Take(10).Sum() % 10 == d[10];
    }

    /// <summary>İlk 9 haneden geçerli TC üretir (demo/test verisi için).</summary>
    public static string Complete(string first9)
    {
        if (first9.Length != 9 || !first9.All(char.IsAsciiDigit) || first9[0] == '0')
            throw new ArgumentException("İlk 9 hane rakam olmalı ve 0 ile başlamamalı.", nameof(first9));
        var d = first9.Select(c => c - '0').ToArray();
        var tenth = ((((d[0] + d[2] + d[4] + d[6] + d[8]) * 7) - (d[1] + d[3] + d[5] + d[7])) % 10 + 10) % 10;
        var eleventh = (d.Sum() + tenth) % 10;
        return first9 + tenth + eleventh;
    }

    /// <summary>"123******01": ilk 3 ve son 2 hane görünür.</summary>
    public static string Mask(string? value) =>
        value is { Length: Length } ? string.Concat(value.AsSpan(0, 3), "******", value.AsSpan(9, 2)) : "***********";
}

/// <summary>
/// Türkiye cep telefonu, tek yardımcı (Faz 1B SMS de bunu kullanır). Kanonik/saklanan biçim E.164: "+905XXXXXXXXX" (13 karakter).
/// </summary>
public static class PhoneNumber
{
    public const int CanonicalLength = 13;

    /// <summary>
    /// "5551234567", "05551234567", "905551234567", "+90 555 123 45 67", "(0555) 123-45-67" gibi biçimleri kabul eder.
    /// Türkiye cep numarası değilse (5 ile başlayan 10 haneli abone numarası değilse) false.
    /// </summary>
    public static bool TryNormalize(string? input, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(input)) return false;
        var trimmed = input.Trim();
        // Yalnızca rakam ve yaygın ayraçlar kabul edilir (harf vb. geçersiz).
        if (trimmed.Any(c => !(char.IsAsciiDigit(c) || c is ' ' or '-' or '(' or ')' or '.' or '+'))) return false;
        if (trimmed.LastIndexOf('+') > 0) return false;
        var digits = new string(trimmed.Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("90") && digits.Length == 12) digits = digits[2..];
        else if (digits.StartsWith('0') && digits.Length == 11) digits = digits[1..];
        if (digits.Length != 10 || digits[0] != '5') return false;
        normalized = "+90" + digits;
        return true;
    }

    public static string Mask(string? phone) =>
        phone is { Length: CanonicalLength } ? string.Concat(phone.AsSpan(0, 6), "***", phone.AsSpan(11, 2)) : "***";
}
