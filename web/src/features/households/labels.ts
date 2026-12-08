import type { HouseholdStatus, NotificationChannel } from '../../api/generated/model';

export const channelLabel = (channel: NotificationChannel | undefined): string => {
  if (channel === 'Sms') return 'SMS';
  if (channel === 'App') return 'Uygulama';
  return '-';
};

export const statusLabel = (status: HouseholdStatus): string =>
  status === 'Active' ? 'Aktif' : 'Pasif';
