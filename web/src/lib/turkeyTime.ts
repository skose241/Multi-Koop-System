import dayjs, { type Dayjs } from 'dayjs';
import timezone from 'dayjs/plugin/timezone';
import utc from 'dayjs/plugin/utc';

dayjs.extend(utc);
dayjs.extend(timezone);

export const TURKEY_TZ = 'Europe/Istanbul';

/** Verilen anın Türkiye saatindeki hali (tarayıcı dilimi ne olursa olsun). */
export function inTurkey(value: string | Date | Dayjs = new Date()): Dayjs {
  return dayjs(value).tz(TURKEY_TZ);
}

/** Türkiye'de bugünün tarihi (`YYYY-MM-DD`). */
export function turkeyToday(now: Date = new Date()): string {
  return inTurkey(now).format('YYYY-MM-DD');
}

/** Takvimde seçilen gün (`YYYY-MM-DD`, takvim günü) Türkiye'de bugün ya da öncesi mi? Yeni fiyat en erken yarın. */
export function isTodayOrBeforeInTurkey(calendarDay: Dayjs, now: Date = new Date()): boolean {
  return calendarDay.format('YYYY-MM-DD') <= turkeyToday(now);
}

/** `YYYY-MM-DD` takvim günü Türkiye'de bugünden önce mi (dönem sonu geçti mi)? */
export function isBeforeTurkeyToday(day: string, now: Date = new Date()): boolean {
  return day < turkeyToday(now);
}

/** Türkiye duvar saati biçimi (tarih + saat; dilim bilgisi yok). */
export const WALL_FORMAT = 'YYYY-MM-DD HH:mm';

/** Türkiye'de şu anın duvar saati (`YYYY-MM-DD HH:mm`). */
export function turkeyNowWall(now: Date = new Date()): string {
  return inTurkey(now).format(WALL_FORMAT);
}

/** Türkiye duvar saatini (`YYYY-MM-DD HH:mm`) UTC ISO zaman damgasına çevirir (tarayıcı dilimi etkilemez). */
export function turkeyWallToIso(wall: string): string {
  return dayjs.tz(wall, TURKEY_TZ).toISOString();
}

/** UTC zaman damgasının Türkiye duvar saati karşılığı (`YYYY-MM-DD HH:mm`). */
export function isoToTurkeyWall(iso: string): string {
  return inTurkey(iso).format(WALL_FORMAT);
}
