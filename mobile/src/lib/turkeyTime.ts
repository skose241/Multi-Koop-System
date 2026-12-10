/**
 * Türkiye saati yardımcıları. Türkiye 2016'dan beri kalıcı UTC+3'tedir (yaz/kış saati yok); bu yüzden
 * saat dilimi veritabanına (Intl) güvenmeden sabit +3 saat kaydırma kullanılır. Telefonun saat dilimi ne
 * olursa olsun "bugün", gün ve ay sınırları Türkiye'ye göredir. Sistem 2016 sonrası verilerle çalışır.
 */
const TURKEY_OFFSET_MS = 3 * 60 * 60 * 1000;
const DATE_ONLY = /^(\d{4})-(\d{2})-(\d{2})$/;

export interface TurkeyParts {
  year: number;
  month: number; // 1-12
  day: number;
  hour: number;
  minute: number;
}

const pad = (n: number, len = 2) => String(n).padStart(len, '0');

/** Bir anı (ISO metni, Date ya da ms) Türkiye duvar saati bileşenlerine çevirir. Geçersizse null. */
export function turkeyParts(value: string | Date | number): TurkeyParts | null {
  const ms = value instanceof Date ? value.getTime() : new Date(value).getTime();
  if (!Number.isFinite(ms)) return null;
  const d = new Date(ms + TURKEY_OFFSET_MS);
  return {
    year: d.getUTCFullYear(),
    month: d.getUTCMonth() + 1,
    day: d.getUTCDate(),
    hour: d.getUTCHours(),
    minute: d.getUTCMinutes(),
  };
}

/** Türkiye'de bugünün tarihi (`YYYY-MM-DD`). */
export function turkeyToday(now: Date = new Date()): string {
  const p = turkeyParts(now)!;
  return `${pad(p.year, 4)}-${pad(p.month)}-${pad(p.day)}`;
}

/** Türkiye'de içinde bulunulan ay (`YYYY-MM`). */
export function turkeyMonth(now: Date = new Date()): string {
  return turkeyToday(now).slice(0, 7);
}

/** `YYYY-MM-DD` takvim gününe gün ekler/çıkarır (saat dilimi etkisiz). */
export function addDays(day: string, days: number): string {
  const m = DATE_ONLY.exec(day);
  if (!m) return day;
  const d = new Date(Date.UTC(Number(m[1]), Number(m[2]) - 1, Number(m[3]) + days));
  return `${pad(d.getUTCFullYear(), 4)}-${pad(d.getUTCMonth() + 1)}-${pad(d.getUTCDate())}`;
}

/** `YYYY-MM` ayına ay ekler/çıkarır. */
export function addMonths(month: string, months: number): string {
  const [y = 0, m = 1] = month.split('-').map(Number);
  const d = new Date(Date.UTC(y, m - 1 + months, 1));
  return `${pad(d.getUTCFullYear(), 4)}-${pad(d.getUTCMonth() + 1)}`;
}

/** Ayın ilk ve son günü. */
export function monthBounds(month: string): { first: string; last: string } {
  const first = `${month}-01`;
  return { first, last: addDays(addMonths(month, 1) + '-01', -1) };
}

const MONTH_NAMES = [
  'Ocak',
  'Şubat',
  'Mart',
  'Nisan',
  'Mayıs',
  'Haziran',
  'Temmuz',
  'Ağustos',
  'Eylül',
  'Ekim',
  'Kasım',
  'Aralık',
];

/** `2026-12` -> `Aralık 2026`. */
export function monthLabel(month: string): string {
  const [y, m] = month.split('-');
  return `${MONTH_NAMES[Number(m) - 1] ?? m} ${y}`;
}

/** `YYYY-MM-DD` takvim günleri `DD.MM.YYYY`; zaman damgaları Türkiye'deki tarihleriyle. */
export function formatTurkeyDate(value: string | null | undefined): string {
  if (!value) return '-';
  const m = DATE_ONLY.exec(value);
  if (m) return `${m[3]}.${m[2]}.${m[1]}`;
  const p = turkeyParts(value);
  return p ? `${pad(p.day)}.${pad(p.month)}.${pad(p.year, 4)}` : '-';
}

/** Zaman damgası Türkiye saatiyle `DD.MM.YYYY SS:DD`. */
export function formatTurkeyDateTime(value: string | Date | null | undefined): string {
  if (!value) return '-';
  const p = turkeyParts(value);
  return p
    ? `${pad(p.day)}.${pad(p.month)}.${pad(p.year, 4)} ${pad(p.hour)}:${pad(p.minute)}`
    : '-';
}

/** Zaman damgasının yalnızca saati (`SS:DD`), Türkiye saatiyle. */
export function formatTurkeyTime(value: string | Date | number): string {
  const p = turkeyParts(value);
  return p ? `${pad(p.hour)}:${pad(p.minute)}` : '-';
}

/** `YYYY-MM-DD` -> `GG.AA` (grafik etiketi). */
export function shortDate(day: string): string {
  const m = DATE_ONLY.exec(day);
  return m ? `${m[3]}.${m[2]}` : day;
}

/** İki takvim günü arasındaki gün sayısı (b - a). */
export function daysBetween(a: string, b: string): number {
  const pa = DATE_ONLY.exec(a);
  const pb = DATE_ONLY.exec(b);
  if (!pa || !pb) return 0;
  return Math.round(
    (Date.UTC(+pb[1]!, +pb[2]! - 1, +pb[3]!) - Date.UTC(+pa[1]!, +pa[2]! - 1, +pa[3]!)) /
      86_400_000,
  );
}

/** Bir zaman damgasının Türkiye'deki takvim günü (`YYYY-MM-DD`). */
export function turkeyDayOf(value: string): string | null {
  const p = turkeyParts(value);
  return p ? `${pad(p.year, 4)}-${pad(p.month)}-${pad(p.day)}` : null;
}

/** Türkiye'de bir sonraki gece yarısına kalan milisaniye (en az 1). */
export function msUntilTurkeyMidnight(now: Date = new Date()): number {
  const DAY = 24 * 60 * 60 * 1000;
  const intoDay = (((now.getTime() + TURKEY_OFFSET_MS) % DAY) + DAY) % DAY;
  return Math.max(1, DAY - intoDay);
}
