import { formatTurkeyDate, formatTurkeyDateTime } from './turkeyTime';

/**
 * Sunucu bazı sayıları string döndürebilir (`number | string`); görüntü için sayıya çevirir.
 * Hesap yapılmaz: yalnızca gösterim. Geçersiz/boş değer NaN döner (çağıran "-" gösterir).
 */
export function toNumber(value: number | string | undefined | null): number {
  if (value === undefined || value === null || value === '') return Number.NaN;
  return typeof value === 'number' ? value : Number(value);
}

/**
 * Türkçe sayı biçimi (binlik ayracı `.`, ondalık `,`). `Intl` kullanılmaz: Hermes/Android'de yerel ayar
 * verisine güvenmek yerine biçimleyici kendimizindir ve her cihazda aynı sonucu verir.
 * En az `minFrac`, en çok `maxFrac` ondalık; fazla sıfırlar `minFrac`'e kadar atılır.
 */
export function formatDecimal(
  value: number | string | undefined | null,
  minFrac: number,
  maxFrac: number,
): string {
  const n = toNumber(value);
  if (!Number.isFinite(n)) return '-';
  const [int = '0', fracRaw = ''] = Math.abs(n).toFixed(maxFrac).split('.');
  let frac = fracRaw;
  while (frac.length > minFrac && frac.endsWith('0')) frac = frac.slice(0, -1);
  const grouped = int.replace(/\B(?=(\d{3})+(?!\d))/g, '.');
  const negative = n < 0 && /[1-9]/.test(int + frac);
  return `${negative ? '-' : ''}${grouped}${frac ? `,${frac}` : ''}`;
}

/** Para tutarı: `1.234,50 ₺`. Yalnızca görüntü biçimi; sunucunun değeri değiştirilmez. */
export function formatMoney(value: number | string | undefined | null): string {
  const text = formatDecimal(value, 2, 2);
  return text === '-' ? '-' : `${text} ₺`;
}

/** Birim fiyat: en az 2, en çok 4 ondalık (`15,2000` yerine `15,20`; `15,2575` korunur). */
export function formatUnitPrice(value: number | string | undefined | null): string {
  const text = formatDecimal(value, 2, 4);
  return text === '-' ? '-' : `${text} ₺`;
}

/** Miktar: en çok 3 ondalık, gereksiz sıfır yok (`12,5`). */
export function formatQuantity(value: number | string | undefined | null): string {
  return formatDecimal(value, 0, 3);
}

/** Kilogram: `12,5 kg`. */
export function formatKg(value: number | string | undefined | null): string {
  const text = formatQuantity(value);
  return text === '-' ? '-' : `${text} kg`;
}

export const formatDate = formatTurkeyDate;
export const formatDateTime = formatTurkeyDateTime;
