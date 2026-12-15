import { milkDateBounds, type MilkDateBounds } from '../../lib/milkDates';
import { turkeyToday } from '../../lib/turkeyTime';

/**
 * Veresiye satış tarihi sınırları. Kasiyer: bugün ve en çok 2 gün öncesi. Geriye sınırsız izni olan (muhasebe):
 * en erken açık dönemin ilk günü (bilinmiyorsa sınırsız), en geç bugün. Gelecek hiçbir zaman girilemez.
 */
export function saleDateBounds(
  canEnterAnyDate: boolean,
  openPeriodStart: string | null,
  now: Date = new Date(),
): MilkDateBounds {
  return canEnterAnyDate
    ? { min: openPeriodStart, max: turkeyToday(now) }
    : milkDateBounds(false, now);
}
