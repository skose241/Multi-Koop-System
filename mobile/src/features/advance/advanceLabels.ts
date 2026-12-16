import type { AdvanceRequestDto, AdvanceStatus } from '../../api/generated/model';

export type AdvanceTone = 'neutral' | 'warn' | 'good' | 'bad';

/** Çiftçiye gösterilen durum yazısı. `isExpiredNow` onaylı talepte "süresi doldu" demektir. */
export function advanceStatusText(a: Pick<AdvanceRequestDto, 'status' | 'isExpiredNow'>): string {
  if (a.status === 'Approved' && a.isExpiredNow) return 'Süresi doldu';
  return STATUS_TEXT[a.status];
}

export function advanceStatusTone(
  a: Pick<AdvanceRequestDto, 'status' | 'isExpiredNow'>,
): AdvanceTone {
  if (a.status === 'Approved' && a.isExpiredNow) return 'bad';
  return STATUS_TONE[a.status];
}

const STATUS_TEXT: Record<AdvanceStatus, string> = {
  Requested: 'Onay bekliyor',
  Approved: 'Onaylandı',
  Rejected: 'Reddedildi',
  Paid: 'Ödendi',
  Cancelled: 'İptal edildi',
  Expired: 'Süresi doldu',
  Reversed: 'Ödeme geri alındı',
};

const STATUS_TONE: Record<AdvanceStatus, AdvanceTone> = {
  Requested: 'warn',
  Approved: 'good',
  Rejected: 'bad',
  Paid: 'good',
  Cancelled: 'neutral',
  Expired: 'bad',
  Reversed: 'neutral',
};

/** Açık talep: onay bekleyen ya da onaylı (süresi dolmuş olsa da sunucu kapatana kadar açık sayılır). */
export const isOpenAdvance = (a: Pick<AdvanceRequestDto, 'status'>) =>
  a.status === 'Requested' || a.status === 'Approved';
