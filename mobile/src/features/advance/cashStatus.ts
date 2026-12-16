import type { CurrentCashDto } from '../../api/generated/model';
import { amountToCents } from '../../lib/money';
import { formatTurkeyDate } from '../../lib/turkeyTime';
import { WEB_CASH_HINT } from './advanceErrors';

/** Kasanın avans ödemesi açısından durumu. */
export type CashStatus =
  /** Bilinmiyor: yetki yok, yükleniyor ya da yüklenemedi. Ödemeyi sunucu denetler. */
  | { kind: 'unknown' }
  | { kind: 'closed' }
  | { kind: 'stale'; businessDate: string }
  | { kind: 'open'; expectedCents: bigint | null };

/** `today`: Türkiye'de bugün (`YYYY-MM-DD`). Açık gün bugüne ait değilse sunucu da ödemeyi reddeder (`cash_day_stale`). */
export function cashStatus(current: CurrentCashDto | undefined, today: string): CashStatus {
  if (!current) return { kind: 'unknown' };
  if (!current.open) return { kind: 'closed' };
  const day = current.open.day;
  if (day.businessDate !== today) return { kind: 'stale', businessDate: day.businessDate };
  return { kind: 'open', expectedCents: amountToCents(day.expectedAmount) };
}

/** Kasa nedeniyle ödeme yapılamıyorsa ne olduğu ve ne yapılacağı; yapılabiliyorsa null. */
export function cashBlockReason(status: CashStatus): string | null {
  switch (status.kind) {
    case 'closed':
      return `Kasa günü açık değil; avans ödenemez. Önce kasa gününü açın. ${WEB_CASH_HINT}`;
    case 'stale':
      return `Açık kasa günü ${formatTurkeyDate(status.businessDate)} tarihli, bugüne ait değil. Önce o günü kapatıp bugünü açın. ${WEB_CASH_HINT}`;
    default:
      return null;
  }
}

/** Beklenen nakit bu avans için yetmiyor mu? (Bilinmiyorsa false: sunucu denetler.) */
export function isInsufficient(status: CashStatus, amountCents: bigint | null): boolean {
  return status.kind === 'open' && status.expectedCents !== null && amountCents !== null
    ? status.expectedCents < amountCents
    : false;
}
