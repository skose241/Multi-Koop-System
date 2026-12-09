import dayjs from 'dayjs';
import { turkeyToday } from './turkeyTime';

/** Toplayıcının geriye dönük kayıt sınırı (gün). Sunucudaki varsayılan `Milk:MaxBackdateDays` ile aynı; kesin denetim sunucudadır. */
export const COLLECTOR_MAX_BACKDATE_DAYS = 2;

/** `YYYY-MM-DD` takvim gününe gün ekler/çıkarır (saat dilimi etkisiz, yalnızca takvim). */
export function addDays(day: string, days: number): string {
  return dayjs(`${day}T12:00:00`).add(days, 'day').format('YYYY-MM-DD');
}

export interface MilkDateBounds {
  /** En erken seçilebilir gün; null = sınırsız geri. */
  min: string | null;
  /** En geç seçilebilir gün (Türkiye'de bugün; gelecek yok). */
  max: string;
}

/** Kayıt tarihi sınırları: muhasebe (CorrectAny) sınırsız geri, toplayıcı en çok 2 gün geri; gelecek hiç yok. */
export function milkDateBounds(canBackdateAny: boolean, now: Date = new Date()): MilkDateBounds {
  const today = turkeyToday(now);
  return { min: canBackdateAny ? null : addDays(today, -COLLECTOR_MAX_BACKDATE_DAYS), max: today };
}

export function isMilkDateAllowed(day: string, bounds: MilkDateBounds): boolean {
  return day <= bounds.max && (bounds.min === null || day >= bounds.min);
}
