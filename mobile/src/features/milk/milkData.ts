import type { MilkDayDto } from '../../api/generated/model';
import { addDays, shortDate } from '../../lib/turkeyTime';

/** O gün için herhangi bir sağım kaydı var mı? (Kayıt yoksa "kayıt yok" denir; 0 yazılmaz.) */
export function hasMilkRecord(day: MilkDayDto): boolean {
  return (
    day.morningRecordId !== null ||
    day.eveningRecordId !== null ||
    day.morningKg !== null ||
    day.eveningKg !== null
  );
}

export interface RecentDay {
  date: string;
  label: string;
  /** Sunucunun verdiği gün toplamı; kayıt yoksa null (0 değil). */
  kg: number | null;
}

/** `endDay` dahil geriye `count` takvim günü; her gün için sunucunun gün toplamı (yoksa null). Hesap yapılmaz. */
export function recentDays(days: MilkDayDto[], endDay: string, count: number): RecentDay[] {
  const byDate = new Map(days.map((d) => [d.date, d]));
  const result: RecentDay[] = [];
  for (let i = count - 1; i >= 0; i--) {
    const date = addDays(endDay, -i);
    const day = byDate.get(date);
    result.push({
      date,
      label: shortDate(date),
      kg: day && hasMilkRecord(day) ? Number(day.totalKg) : null,
    });
  }
  return result;
}
