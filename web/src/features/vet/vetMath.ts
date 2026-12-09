import type { MoneyLimits } from '../../lib/moneyInput';

/** Giriş sınırları (sunucudaki `VetLimits` ile aynı; son söz sunucudadır). */
export const QUANTITY_LIMITS: MoneyLimits = { maxDecimals: 3, min: 0.001, max: 100_000 };
export const UNIT_PRICE_LIMITS: MoneyLimits = { maxDecimals: 4, min: 0, max: 1_000_000 };
export const PAYMENT_LIMITS: MoneyLimits = { maxDecimals: 2, min: 0.01, max: 1_000_000_000 };

function toScaled(value: string, scale: number): bigint | null {
  const m = /^(\d+)(?:\.(\d+))?$/.exec(value);
  if (!m) return null;
  const frac = (m[2] ?? '').padEnd(scale, '0');
  if (frac.length > scale) return null;
  return BigInt(m[1]! + frac);
}

/**
 * Satır tutarı ÖNİZLEMESİ (kuruş): miktar x birim fiyat, kuruşa yarım yukarı yuvarlanır
 * (sunucudaki `Money.LineAmount` ile aynı kural; ondalık kayma olmaması için tamsayı aritmetiği).
 * Yalnızca görüntü içindir; kayıtlı tutarı sunucu hesaplar. Geçersiz giriş için null.
 * `quantity` ve `unitPrice` noktalı ondalık string'lerdir (parseMoney çıktısı).
 */
export function previewLineCents(quantity: string, unitPrice: string): bigint | null {
  const q = toScaled(quantity, 3);
  const p = toScaled(unitPrice, 4);
  if (q === null || p === null) return null;
  // 3 + 4 = 7 ondalık; kuruşa inmek için 10^5'e bölünür (yarım yukarı).
  return (q * p + 50_000n) / 100_000n;
}

export function centsToNumber(cents: bigint): number {
  return Number(cents) / 100;
}

/** Sunucu tutarını ("150.5000", 150.5) Türkçe giriş metnine çevirir ("150,5"). */
export function priceToText(value: number | string | null | undefined): string {
  if (value === null || value === undefined) return '';
  const n = Number(value);
  if (!Number.isFinite(n)) return '';
  return n.toFixed(4).replace(/0+$/, '').replace(/\.$/, '').replace('.', ',');
}

/** Küpe numarası: boşluklar atılır, büyük harfe çevrilir; geçerliyse null, değilse Türkçe hata. */
export function normalizeEarTag(input: string): string {
  return input.replace(/\s+/g, '').toUpperCase();
}

export function earTagError(input: string): string | null {
  const t = normalizeEarTag(input);
  if (t === '') return 'Küpe numarası zorunludur.';
  if (!/^[A-Z0-9-]{4,20}$/.test(t)) {
    return 'Küpe numarası 4-20 karakter olmalı; yalnızca harf, rakam ve "-" içerebilir.';
  }
  return null;
}

/** Noktalı ondalık string'i ("12.5") kuruşa çevirir; en çok 2 ondalık, aksi halde null. */
export function toCents(value: string): bigint | null {
  const scaled = toScaled(value, 2);
  return scaled;
}

export function centsToText(cents: bigint): string {
  const s = cents.toString().padStart(3, '0');
  return `${s.slice(0, -2)},${s.slice(-2)}`;
}
