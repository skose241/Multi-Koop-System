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
