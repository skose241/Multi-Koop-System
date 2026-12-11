import type { PriceVersionDto } from '../../api/generated/model';
import { daysBetween, shortDate, turkeyDayOf, turkeyToday } from '../../lib/turkeyTime';

/** İptal edilen sürümler hiç yürürlüğe girmedi: grafikte ve listede gösterilmez. */
export function activeVersions(versions: PriceVersionDto[]): PriceVersionDto[] {
  return versions.filter((v) => !v.voidedAt);
}

export interface StepPoint {
  /** Türkiye takvim günü (`YYYY-MM-DD`). */
  day: string;
  price: number;
  /** Yeni fiyatın başladığı nokta (etiket burada gösterilir). */
  isStart: boolean;
}

/**
 * Basamaklı fiyat serisi (web `toChartData` mantığı): her sürüm kendi gününde başlar, bir sonrakinin gününe kadar
 * sabit kalır; son basamak bugüne (gelecek tarihli sürüm varsa onun gününe) uzatılır. Yalnızca görüntü; fiyatlar sunucudan.
 */
export function stepPoints(versions: PriceVersionDto[], now: Date = new Date()): StepPoint[] {
  const sorted = activeVersions(versions)
    .map((v) => ({ day: turkeyDayOf(v.validFrom), price: Number(v.price) }))
    .filter((v): v is { day: string; price: number } => v.day !== null && Number.isFinite(v.price))
    .sort((a, b) => a.day.localeCompare(b.day));
  const points: StepPoint[] = [];
  sorted.forEach((v, i) => {
    const prev = sorted[i - 1];
    // Önceki fiyat, yeni fiyatın gününe kadar sürer (dikey basamak).
    if (prev) points.push({ day: v.day, price: prev.price, isStart: false });
    points.push({ day: v.day, price: v.price, isStart: true });
  });
  const last = sorted[sorted.length - 1];
  const today = turkeyToday(now);
  if (last && last.day < today) points.push({ day: today, price: last.price, isStart: false });
  return points;
}

export interface ChartLinePoint {
  value: number;
  spacing: number;
  label?: string;
  hideDataPoint: boolean;
}

/**
 * Zaman orantılı yatay aralıklı çizgi verisi. `width` çizim genişliği (px). Etiketler, öncekinden en az
 * `minLabelGap` px uzaktaysa konur (çakışmayı önler); tam tarih listesi grafiğin altındadır.
 */
export function toLineData(points: StepPoint[], width: number, minLabelGap = 52): ChartLinePoint[] {
  const first = points[0];
  const last = points[points.length - 1];
  if (!first || !last) return [];
  const total = daysBetween(first.day, last.day);
  const perDay = total > 0 ? width / total : 0;
  let sinceLabel = Number.POSITIVE_INFINITY;
  return points.map((p, i) => {
    const prev = points[i - 1];
    const spacing = prev ? daysBetween(prev.day, p.day) * perDay : 0;
    sinceLabel += spacing;
    const labelled = p.isStart && sinceLabel >= minLabelGap;
    if (labelled) sinceLabel = 0;
    return {
      value: p.price,
      spacing,
      label: labelled ? shortDate(p.day) : undefined,
      hideDataPoint: !p.isStart,
    };
  });
}
