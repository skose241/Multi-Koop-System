import { EVENING_STARTS_AT_HOUR } from './limits';
import type { Session } from './types';
import { addDays, turkeyParts, turkeyToday } from '../lib/turkeyTime';

/** Düzeltilmiş "şimdi": telefon saati + (sunucu - telefon) farkı. */
export function correctedNow(offsetMs: number, phoneNowMs: number = Date.now()): Date {
  return new Date(phoneNowMs + offsetMs);
}

export function correctedToday(offsetMs: number, phoneNowMs: number = Date.now()): string {
  return turkeyToday(correctedNow(offsetMs, phoneNowMs));
}

/** Pakette gelen sunucu saatinden saat farkı; istek süresinin ortası esas alınır. */
export function computeOffset(serverTimeIso: string, requestStartMs: number, receivedMs: number) {
  const server = new Date(serverTimeIso).getTime();
  if (!Number.isFinite(server)) return 0;
  return Math.round(server - (requestStartMs + receivedMs) / 2);
}

export function defaultSession(now: Date): Session {
  const hour = turkeyParts(now)?.hour ?? 0;
  return hour < EVENING_STARTS_AT_HOUR ? 'Morning' : 'Evening';
}

/** Girilebilir günler: bugünden `maxBackdateDays` geriye (en yeni önce). */
export function allowedDays(today: string, maxBackdateDays: number): string[] {
  return Array.from({ length: maxBackdateDays + 1 }, (_, i) => addDays(today, -i));
}

export function isDayAllowed(day: string, today: string, maxBackdateDays: number): boolean {
  return day <= today && day >= addDays(today, -maxBackdateDays);
}

/**
 * Sunucu `measuredAt` gelecekte kalırsa isteği reddeder. Düzeltilmiş "şimdi"den ileride kalan değer GÖNDERİLMEZ
 * (alan isteğe bağlıdır; sunucu kendi saatini yazar).
 */
export function safeMeasuredAt(measuredAtIso: string, now: Date): string | null {
  const ms = new Date(measuredAtIso).getTime();
  if (!Number.isFinite(ms) || ms > now.getTime()) return null;
  return measuredAtIso;
}
