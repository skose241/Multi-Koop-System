import type { MilkSession, MilkSource } from '../../api/generated/model';

export const SESSIONS: { value: MilkSession; label: string }[] = [
  { value: 'Morning', label: 'Sabah' },
  { value: 'Evening', label: 'Akşam' },
];

export function sessionLabel(session: string): string {
  return session === 'Morning' ? 'Sabah' : session === 'Evening' ? 'Akşam' : session;
}

export function sourceLabel(source: MilkSource | string): string {
  return source === 'Device' ? 'Cihaz' : source === 'Manual' ? 'Elle giriş' : source;
}
