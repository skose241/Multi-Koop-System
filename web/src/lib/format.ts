import dayjs from 'dayjs';
import { inTurkey } from './turkeyTime';

/** Sunucu bazı sayıları string döndürebilir (`number | string`); görüntü için sayıya çevirir. */
export function toNumber(value: number | string | undefined | null): number {
  if (value === undefined || value === null) return 0;
  return typeof value === 'number' ? value : Number(value);
}

const DATE_ONLY = /^\d{4}-\d{2}-\d{2}$/;

/** Anlar (ISO zaman damgası) Türkiye saatinde gösterilir; `YYYY-MM-DD` takvim günleri olduğu gibi. */
export function formatDateTime(value: string | null | undefined): string {
  return value ? inTurkey(value).format('DD.MM.YYYY HH:mm') : '-';
}

export function formatDate(value: string | null | undefined): string {
  if (!value) return '-';
  return DATE_ONLY.test(value)
    ? dayjs(value).format('DD.MM.YYYY')
    : inTurkey(value).format('DD.MM.YYYY');
}

const moneyFormat = new Intl.NumberFormat('tr-TR', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

/** Para tutarı: `1.234,56 TL`. Yalnızca görüntü biçimi; sunucunun değeri değiştirilmez. */
export function formatMoney(value: number | string | undefined | null): string {
  return `${moneyFormat.format(toNumber(value))} TL`;
}

/** İşaretli tutar (`+1.234,56 TL` / `-1.234,56 TL`). */
export function formatSignedMoney(value: number | string | undefined | null): string {
  const n = toNumber(value);
  return `${n > 0 ? '+' : n < 0 ? '-' : ''}${moneyFormat.format(Math.abs(n))} TL`;
}

const priceFormat = new Intl.NumberFormat('tr-TR', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 4,
});

/** Birim fiyat (en fazla 4 ondalık). */
export function formatUnitPrice(value: number | string | undefined | null): string {
  return `${priceFormat.format(toNumber(value))} TL`;
}

const quantityFormat = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 3 });

export function formatQuantity(value: number | string | undefined | null): string {
  return quantityFormat.format(toNumber(value));
}
