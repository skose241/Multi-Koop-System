namespace MultiKoop.Api.Common;

/// <summary>
/// Para yuvarlama kuralı: TEK yer. Kuruş (2 ondalık), SATIR bazında, <see cref="MidpointRounding.AwayFromZero"/>.
/// Defter satırının tutarı miktar x birim fiyat'tan burada hesaplanır; toplamlar zaten kuruşlu satırların toplamıdır.
/// </summary>
public static class Money
{
    public const int Scale = 2;

    public static decimal Round(decimal value) => Math.Round(value, Scale, MidpointRounding.AwayFromZero);

    /// <summary>Satır tutarı = yuvarla(miktar x birim fiyat).</summary>
    public static decimal LineAmount(decimal quantity, decimal unitPrice) => Round(quantity * unitPrice);

    /// <summary>Değer en fazla kuruş hassasiyetinde mi (ör. 12,345 değil)?</summary>
    public static bool IsCents(decimal value) => Round(value) == value;
}
