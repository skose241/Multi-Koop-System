import { formatTurkeyDate, turkeyDayOf } from '../../lib/turkeyTime';

/**
 * Onaylı avansın SON ÖDEME GÜNÜ (`YYYY-MM-DD`, Türkiye takvim günü). Sunucudaki `expiresAt` o günün BİTİŞİdir
 * (ertesi günün 00:00'ı, dahil değil); bu yüzden bir milisaniye geri alınıp gün okunur. Doğrudan `expiresAt`
 * gününü göstermek bir gün ileri kaydırır.
 */
export function lastPayableDay(expiresAt: string | null | undefined): string | null {
  if (!expiresAt) return null;
  const ms = new Date(expiresAt).getTime();
  if (!Number.isFinite(ms)) return null;
  return turkeyDayOf(new Date(ms - 1).toISOString());
}

/** `gg.aa.yyyy` ya da null. */
export function lastPayableDayText(expiresAt: string | null | undefined): string | null {
  const day = lastPayableDay(expiresAt);
  return day ? formatTurkeyDate(day) : null;
}
