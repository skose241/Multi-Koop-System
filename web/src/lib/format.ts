import dayjs from 'dayjs';

/** Sunucu bazı sayıları string döndürebilir (`number | string`); görüntü için sayıya çevirir. */
export function toNumber(value: number | string | undefined | null): number {
  if (value === undefined || value === null) return 0;
  return typeof value === 'number' ? value : Number(value);
}

export function formatDateTime(value: string | null | undefined): string {
  return value ? dayjs(value).format('DD.MM.YYYY HH:mm') : '-';
}

export function formatDate(value: string | null | undefined): string {
  return value ? dayjs(value).format('DD.MM.YYYY') : '-';
}
