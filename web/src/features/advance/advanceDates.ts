import { inTurkey } from '../../lib/turkeyTime';

/**
 * Onaylı avansın son ödeme günü (Türkiye takvim günü, `gg.aa.yyyy`). Sunucudaki `expiresAt`, son günün
 * sonudur (ertesi günün 00:00'ı, dahil değil); bu yüzden bir milisaniye geri alınıp gün alınır.
 */
export function lastPayableDayText(expiresAt: string | null | undefined): string | null {
  if (!expiresAt) return null;
  return inTurkey(expiresAt).subtract(1, 'millisecond').format('DD.MM.YYYY');
}

export function lastPayableDayLabel(expiresAt: string | null | undefined): string | null {
  const day = lastPayableDayText(expiresAt);
  return day ? `${day} gün sonuna kadar` : null;
}
