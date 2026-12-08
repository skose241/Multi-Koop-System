import dayjs from 'dayjs';
import type { PriceVersionDto } from '../../api/generated/model';
import { toNumber } from '../../lib/format';
import type { PricePoint } from './PriceChart';

export type PriceVersionRow = PriceVersionDto;

export function isVoided(v: PriceVersionRow): boolean {
  return !!v.voidedAt;
}

/** İptal edilenler grafikte yok; basamak son noktadan "bugüne" uzatılır (yalnızca görüntü). */
export function toChartData(versions: PriceVersionRow[], now = new Date()): PricePoint[] {
  const points = versions
    .filter((v) => !isVoided(v))
    .map((v) => ({ date: dayjs(v.validFrom).toDate(), price: toNumber(v.price) }))
    .sort((a, b) => a.date.getTime() - b.date.getTime());
  const last = points[points.length - 1];
  if (last && last.date.getTime() < now.getTime()) points.push({ date: now, price: last.price });
  return points;
}
