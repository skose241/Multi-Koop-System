import type { CellStatus } from '../../offline/collectModel';
import type { Session } from '../../offline/types';
import { formatTurkeyDate } from '../../lib/turkeyTime';

export const sessionLabel = (s: Session) => (s === 'Morning' ? 'Sabah' : 'Akşam');

/** Durum her zaman YAZIYLA gösterilir (yalnızca renk değil). */
export const STATUS_TEXT: Record<CellStatus, string> = {
  empty: 'Girilmedi',
  queued: 'Telefonda, gönderilecek',
  sent: 'Gönderildi',
  problem: 'Sorunlu',
  other: 'Başka toplayıcı girdi',
};

export const STATUS_TONE: Record<CellStatus, 'neutral' | 'warn' | 'good' | 'bad'> = {
  empty: 'neutral',
  queued: 'warn',
  sent: 'good',
  problem: 'bad',
  other: 'neutral',
};

export function dayLabel(day: string, today: string): string {
  const diff = Math.round(
    (Date.parse(`${today}T00:00:00Z`) - Date.parse(`${day}T00:00:00Z`)) / 86_400_000,
  );
  const date = formatTurkeyDate(day);
  if (diff === 0) return `Bugün (${date})`;
  if (diff === 1) return `Dün (${date})`;
  return `${diff} gün önce (${date})`;
}

const MONTHS = [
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
const WEEKDAYS = ['Pazar', 'Pazartesi', 'Salı', 'Çarşamba', 'Perşembe', 'Cuma', 'Cumartesi'];

/** "10 Aralık 2026 Perşembe" (gün adıyla; saati yanlış telefonda yanlış günü fark ettirmek için). */
export function longDateLabel(day: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(day);
  if (!m) return day;
  const d = new Date(`${day}T00:00:00Z`);
  return `${Number(m[3])} ${MONTHS[Number(m[2]) - 1] ?? ''} ${m[1]} ${WEEKDAYS[d.getUTCDay()] ?? ''}`;
}

export const CLOCK_WARNING =
  'Telefonun saati yanlış. Ayarlardan otomatik tarih ve saati açın, sonra listeyi yenileyin.';
