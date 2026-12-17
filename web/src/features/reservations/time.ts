import dayjs from 'dayjs';
import { formatQuantity } from '../../lib/format';
import { TURKEY_TZ, inTurkey, turkeyWallToIso } from '../../lib/turkeyTime';

/** Rezervasyon saatleri yarım saat adımıyla girilir (sunucu kuralı). */
export const STEP_MINUTES = 30;
export const MIN_MINUTES = 60;
export const MAX_MINUTES = 24 * 60;

/** `00:00`, `00:30` ... `23:30` */
export const HALF_HOUR_TIMES: string[] = Array.from({ length: 48 }, (_, i) => {
  const h = String(Math.floor(i / 2)).padStart(2, '0');
  return `${h}:${i % 2 === 0 ? '00' : '30'}`;
});

/** Dakika cinsinden süre -> "2 saat", "2,5 saat" (yalnızca görüntü). */
export function formatMinutes(minutes: number): string {
  return `${formatQuantity(minutes / 60)} saat`;
}

/** Süre seçenekleri: en az 1 saat, yarım saat adımı, en çok 24 saat. */
export function durationOptions(minMinutes = MIN_MINUTES, maxMinutes = MAX_MINUTES) {
  const result: { value: number; label: string }[] = [];
  for (let m = minMinutes; m <= maxMinutes; m += STEP_MINUTES) {
    result.push({ value: m, label: formatMinutes(m) });
  }
  return result;
}

/** Sunucunun ondalık saat değerini ("2.50", 2.5) tam sayı dakikaya çevirir (kayan nokta hesabı yok). */
export function hoursToMinutes(hours: number | string | null | undefined): number {
  if (hours === null || hours === undefined) return 0;
  const text = String(hours).trim();
  const m = /^(\d+)(?:\.(\d+))?$/.exec(text);
  if (!m) return 0;
  const whole = Number(m[1]) * 60;
  const frac = m[2] ? Math.round((Number('0.' + m[2]) * 60) / STEP_MINUTES) * STEP_MINUTES : 0;
  return whole + frac;
}

/** Yarım saat adımlı dakika -> sunucuya gidecek saat sayısı (yarım katları ikilik tabanda tam gösterilir). */
export function minutesToHoursValue(minutes: number): number {
  return minutes / 60;
}

/** Türkiye takvim günü + saat -> UTC zaman damgası. */
export function wallToIso(date: string, time: string): string {
  return turkeyWallToIso(`${date} ${time}`);
}

/** Başlangıç (Türkiye günü + saati) ile dakika cinsinden süreden bitiş anı. */
export function endIso(date: string, time: string, minutes: number): string {
  return dayjs.tz(`${date} ${time}`, TURKEY_TZ).add(minutes, 'minute').toISOString();
}

/** UTC anının Türkiye'deki günü ve saati. */
export function splitIso(iso: string): { date: string; time: string } {
  const t = inTurkey(iso);
  return { date: t.format('YYYY-MM-DD'), time: t.format('HH:mm') };
}

/** İki an arasındaki dakika (tam sayı). */
export function minutesBetween(startIso: string, endIsoValue: string): number {
  return dayjs(endIsoValue).diff(dayjs(startIso), 'minute');
}

/** "17.12.2026 14:00 - 16:00" ya da gece yarısını aşıyorsa "17.12.2026 22:00 - 18.12.2026 02:00". Türkiye saati. */
export function formatRange(startAt: string, endAt: string): string {
  const s = inTurkey(startAt);
  const e = inTurkey(endAt);
  if (s.format('YYYY-MM-DD') === e.format('YYYY-MM-DD')) {
    return `${s.format('DD.MM.YYYY HH:mm')} - ${e.format('HH:mm')}`;
  }
  return `${s.format('DD.MM.YYYY HH:mm')} - ${e.format('DD.MM.YYYY HH:mm')}`;
}

export interface DaySegment {
  /** Günün başından itibaren yüzde (0-100). */
  leftPct: number;
  widthPct: number;
  /** İş bu günden önce başlamış (gece yarısını aşıyor). */
  continuesBefore: boolean;
  /** İş bu günden sonra bitiyor (gece yarısını aşıyor). */
  continuesAfter: boolean;
}

/** Bir işin Türkiye takvim günüyle (`YYYY-MM-DD`) kesişen kısmı; kesişmiyorsa null. Gece yarısını aşan iş iki günde de görünür. */
export function clipToDay(startAt: string, endAt: string, day: string): DaySegment | null {
  const dayStart = dayjs.tz(`${day} 00:00`, TURKEY_TZ);
  const dayEnd = dayStart.add(1, 'day');
  const s = dayjs(startAt);
  const e = dayjs(endAt);
  if (!(s.isBefore(dayEnd) && e.isAfter(dayStart))) return null;
  const from = s.isBefore(dayStart) ? dayStart : s;
  const to = e.isAfter(dayEnd) ? dayEnd : e;
  const total = dayEnd.diff(dayStart, 'minute');
  const left = from.diff(dayStart, 'minute');
  const width = to.diff(from, 'minute');
  return {
    leftPct: (left / total) * 100,
    widthPct: (width / total) * 100,
    continuesBefore: s.isBefore(dayStart),
    continuesAfter: e.isAfter(dayEnd),
  };
}

/** Bir günün (Türkiye) başlangıç ve ertesi gün başlangıç anları (takvim isteği için). */
export function dayBounds(day: string, days = 1): { from: string; to: string } {
  const start = dayjs.tz(`${day} 00:00`, TURKEY_TZ);
  return { from: start.toISOString(), to: start.add(days, 'day').toISOString() };
}

/** `YYYY-MM-DD` gününe gün ekler (takvim günü aritmetiği; saat dilimi etkilemez). */
export function addDays(day: string, n: number): string {
  return dayjs(day).add(n, 'day').format('YYYY-MM-DD');
}

/** Hafta başı (pazartesi). */
export function startOfWeek(day: string): string {
  const d = dayjs(day);
  const offset = (d.day() + 6) % 7;
  return d.subtract(offset, 'day').format('YYYY-MM-DD');
}

const DAY_NAMES = ['Pazar', 'Pazartesi', 'Salı', 'Çarşamba', 'Perşembe', 'Cuma', 'Cumartesi'];
export function dayLabel(day: string): string {
  const d = dayjs(day);
  return `${d.format('DD.MM.YYYY')} ${DAY_NAMES[d.day()]}`;
}

export type GapUnit = 'day' | 'hour';

/** Ara süresi (saat) alana gün olarak yazılır; 24'ün katı değilse değer bozulmasın diye saat olarak gösterilir. */
export function gapToField(hours: number): { value: number; unit: GapUnit } {
  return hours > 0 && hours % 24 === 0
    ? { value: hours / 24, unit: 'day' }
    : { value: hours, unit: 'hour' };
}

/** Alandaki değer + birim -> sunucuya giden saat. */
export function fieldToGapHours(value: number, unit: GapUnit): number {
  return unit === 'day' ? value * 24 : value;
}
