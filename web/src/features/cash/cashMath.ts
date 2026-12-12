import type { MoneyLimits } from '../../lib/moneyInput';

/** Kasa tutarı giriş sınırları (sunucudaki üst sınırla aynı; son söz sunucudadır). Sayım tutarı 0 olabilir. */
export const COUNT_LIMITS: MoneyLimits = { maxDecimals: 2, min: 0, max: 100_000_000 };
export const MOVEMENT_LIMITS: MoneyLimits = { maxDecimals: 2, min: 0.01, max: 100_000_000 };
/** Veresiye üst sınırı sunucudaki varsayılan `Shop:MaxSaleAmount` ile aynı (son söz sunucuda). */
export const SALE_LIMITS: MoneyLimits = { maxDecimals: 2, min: 0.01, max: 1_000_000 };

/** Sunucu tutarını ("1250.50", 1250.5, "-3") kuruşa çevirir; ondalık kayması olmasın diye tamsayı aritmetiği. */
export function amountToCents(value: number | string | null | undefined): bigint | null {
  if (value === null || value === undefined) return null;
  const text = typeof value === 'number' ? value.toFixed(2) : value.trim();
  const m = /^(-)?(\d+)(?:\.(\d+))?$/.exec(text);
  if (!m) return null;
  const frac = (m[3] ?? '').padEnd(2, '0');
  if (frac.length > 2 && /[1-9]/.test(frac.slice(2))) return null;
  const cents = BigInt(m[2]! + frac.slice(0, 2));
  return m[1] ? -cents : cents;
}

export function centsToAmount(cents: bigint): number {
  return Number(cents) / 100;
}

/**
 * Gün sonu fark ÖNİZLEMESİ: sayılan - beklenen (negatif eksik, pozitif fazla). Yalnızca görüntü içindir;
 * kayıtlı farkı sunucu hesaplar ve kapanış yanıtında döner.
 */
export function previewDifference(
  counted: string,
  expected: number | string,
): { cents: bigint; amount: number } | null {
  const c = amountToCents(counted);
  const e = amountToCents(expected);
  if (c === null || e === null) return null;
  const cents = c - e;
  return { cents, amount: centsToAmount(cents) };
}

/** Fark metni: negatif "Kasada eksik", pozitif "Kasada fazla", sıfır "Fark yok". */
export function differenceKind(
  value: number | string | null | undefined,
): 'short' | 'over' | 'none' {
  const c = amountToCents(value);
  if (c === null || c === 0n) return 'none';
  return c < 0n ? 'short' : 'over';
}

export const DIFFERENCE_LABEL = {
  short: 'Kasada eksik',
  over: 'Kasada fazla',
  none: 'Fark yok',
} as const;

/** Sunucu tutarını Türkçe giriş metnine çevirir ("1250.5" -> "1.250,50"); MoneyInput başlangıç değeri için. */
export function amountToInputText(value: number | string | null | undefined): string {
  const cents = amountToCents(value);
  if (cents === null) return '';
  const abs = cents < 0n ? -cents : cents;
  const int = (abs / 100n).toString().replace(/\B(?=(\d{3})+(?!\d))/g, '.');
  const frac = (abs % 100n).toString().padStart(2, '0');
  return `${cents < 0n ? '-' : ''}${int},${frac}`;
}
