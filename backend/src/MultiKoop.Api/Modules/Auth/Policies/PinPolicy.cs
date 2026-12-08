namespace MultiKoop.Api.Modules.Auth.Policies;

/// <summary>PIN kuralının hangi maddeye takıldığı.</summary>
public enum PinViolation
{
    None,
    Format,
    AllSameDigits,
    Sequential,
    RepeatingPattern,
    BirthYear,
    ContainsNationalId,
    ContainsPhone,
}

/// <summary>
/// PIN kuralları (saf sınıf; DB'den bağımsız). PIN 6 hane, yalnızca rakam olmalı ve kolay tahmin edilen biçimlerde olmamalı:
/// <list type="bullet">
/// <item>tüm haneler aynı (111111);</item>
/// <item>ardışık artan/azalan; DÖNGÜSEL dahil (123456, 654321, 890123, 321098): her komşu fark mod 10'a göre +1 ya da hep -1;</item>
/// <item>tekrarlı desen: 1-3 haneli bir bloğun tekrarı (121212, 123123, 100100) ve ikili çiftler (112233, 223344: aabbcc);</item>
/// <item>doğum yılı biçimi: 19 ya da 20 ile başlayan (19xx/20xx);</item>
/// <item>kişinin TC'sinin ya da telefonunun herhangi 6 haneli ardışık parçası (telefon için 5XXXXXXXXX, 05XXXXXXXXX ve 905XXXXXXXXX biçimleri).</item>
/// </list>
/// </summary>
public static class PinPolicy
{
    public const int Length = 6;

    public static PinViolation Check(string? pin, string? nationalId = null, string? phoneE164 = null)
    {
        if (pin is not { Length: Length } || !pin.All(char.IsAsciiDigit)) return PinViolation.Format;
        if (pin.All(c => c == pin[0])) return PinViolation.AllSameDigits;
        if (IsSequential(pin)) return PinViolation.Sequential;
        if (IsRepeatingPattern(pin)) return PinViolation.RepeatingPattern;
        if (pin.StartsWith("19", StringComparison.Ordinal) || pin.StartsWith("20", StringComparison.Ordinal)) return PinViolation.BirthYear;
        if (!string.IsNullOrEmpty(nationalId) && ContainsWindow(nationalId, pin)) return PinViolation.ContainsNationalId;
        if (!string.IsNullOrEmpty(phoneE164) && PhoneForms(phoneE164).Any(f => ContainsWindow(f, pin))) return PinViolation.ContainsPhone;
        return PinViolation.None;
    }

    public static string Message(PinViolation v) => v switch
    {
        PinViolation.None => "",
        PinViolation.Format => "PIN tam olarak 6 haneli olmalı ve yalnızca rakam içermelidir.",
        PinViolation.AllSameDigits => "PIN'in tüm haneleri aynı olamaz (örn. 111111).",
        PinViolation.Sequential => "PIN ardışık rakamlardan oluşamaz (örn. 123456, 654321).",
        PinViolation.RepeatingPattern => "PIN tekrarlı bir desen olamaz (örn. 121212, 123123, 112233).",
        PinViolation.BirthYear => "PIN doğum yılı biçiminde (19.. / 20.. ile başlayan) olamaz.",
        PinViolation.ContainsNationalId => "PIN, TC kimlik numaranızın bir parçası olamaz.",
        PinViolation.ContainsPhone => "PIN, telefon numaranızın bir parçası olamaz.",
        _ => "PIN geçersiz.",
    };

    private static bool IsSequential(string pin)
    {
        var up = true; var down = true;
        for (var i = 1; i < pin.Length; i++)
        {
            var diff = ((pin[i] - pin[i - 1]) % 10 + 10) % 10;
            if (diff != 1) up = false;
            if (diff != 9) down = false;
        }
        return up || down;
    }

    private static bool IsRepeatingPattern(string pin)
    {
        // 1, 2 ya da 3 haneli bloğun tam tekrarı (111111 zaten ayrı kural).
        foreach (var block in new[] { 1, 2, 3 })
        {
            if (pin.Length % block != 0) continue;
            var ok = true;
            for (var i = block; i < pin.Length; i++)
                if (pin[i] != pin[i - block]) { ok = false; break; }
            if (ok) return true;
        }
        // aabbcc
        return pin[0] == pin[1] && pin[2] == pin[3] && pin[4] == pin[5];
    }

    private static bool ContainsWindow(string digits, string pin) => digits.Contains(pin, StringComparison.Ordinal);

    private static IEnumerable<string> PhoneForms(string phoneE164)
    {
        var d = new string(phoneE164.Where(char.IsAsciiDigit).ToArray()); // 905XXXXXXXXX
        if (d.StartsWith("90") && d.Length == 12)
        {
            yield return d;            // 905XXXXXXXXX
            yield return "0" + d[2..]; // 05XXXXXXXXX
        }
        else yield return d;
    }
}
