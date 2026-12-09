import { parseMoney, type MoneyLimits, type MoneyParse } from './moneyInput';

/** Süt miktarı (kg): en çok 3 ondalık, sıfırdan büyük. Üst sınırı sunucu denetler (ayarlanabilir). */
export const KG_LIMITS: MoneyLimits = { maxDecimals: 3, min: 0.001 };

/**
 * Türkçe biçimli kg girişini ("1.234,5") sunucuya gidecek noktalı string'e ("1234.5") çevirir.
 * Ayrıştırma `parseMoney` ile aynıdır (binlik ".", ondalık ","); yalnızca mesajlar kg'ye uyarlanmıştır.
 */
export function parseKg(text: string | null | undefined): MoneyParse {
  const result = parseMoney(text, KG_LIMITS);
  if (result.ok) return result;
  return {
    ok: false,
    error: result.error === 'Tutar girin.' ? 'Miktarı (kg) girin.' : result.error,
  };
}
