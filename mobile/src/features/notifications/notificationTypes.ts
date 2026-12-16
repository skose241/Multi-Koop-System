import type { AppStackParamList } from '../../navigation/types';

export interface NotificationTarget {
  screen: 'Prices' | 'Milk' | 'Animals' | 'MyAdvances';
  params?: AppStackParamList['Animals'];
}

interface TypeMeta {
  label: string;
  target?: NotificationTarget & { text: string; permission?: string };
}

const advance = (label: string): TypeMeta => ({
  label,
  target: {
    screen: 'MyAdvances',
    text: 'Avans taleplerime git',
    permission: 'Advance.Request.Own',
  },
});

/** Avans bildirimi mi? (Açılırken avans verisi taze çekilir.) */
export const isAdvanceType = (type: string) => type.startsWith('advance.');

/** Bildirim türleri (web `notificationTypes` ile aynı). Bilinmeyen tür: etiket ve bağlantı olmadan düz gösterilir. */
const TYPES: Record<string, TypeMeta> = {
  'prices.changed': { label: 'Fiyat', target: { screen: 'Prices', text: 'Fiyatlara git' } },
  'prices.change_voided': {
    label: 'Fiyat iptali',
    target: { screen: 'Prices', text: 'Fiyatlara git' },
  },
  'milk.recorded': {
    label: 'Süt kaydı',
    target: { screen: 'Milk', text: 'Süt ekranına git', permission: 'Milk.Record.View.Own' },
  },
  'milk.corrected': {
    label: 'Süt düzeltmesi',
    target: { screen: 'Milk', text: 'Süt ekranına git', permission: 'Milk.Record.View.Own' },
  },
  // Avans bildirimi talep kimliği TAŞIMAZ; hedef, en yeni talebin en üstte göründüğü Taleplerim ekranıdır.
  'advance.approved': advance('Avans onaylandı'),
  'advance.rejected': advance('Avans reddedildi'),
  'advance.expired': advance('Avans süresi doldu'),
  'advance.cancelled': advance('Avans iptali'),
  'vet.reminder': {
    label: 'Veteriner kontrolü',
    target: {
      screen: 'Animals',
      params: { tab: 'checks' },
      text: 'Yaklaşan kontrollere git',
      permission: 'Vet.Records.View.Own',
    },
  },
};

/** Güvenlik bildirimleri (`security.*`): uyarı olarak öne çıkar, gezinme bağlantısı yoktur. */
export const isSecurityType = (type: string) => type.startsWith('security.');

export function notificationTypeLabel(type: string): string | null {
  if (isSecurityType(type)) return 'Güvenlik';
  return TYPES[type]?.label ?? null;
}

/** Bu bildirimden gidilecek ekran (izin yoksa ya da tür bilinmiyorsa null). */
export function notificationTarget(
  type: string,
  hasPermission: (p: string) => boolean,
): (NotificationTarget & { text: string }) | null {
  const t = TYPES[type]?.target;
  if (!t) return null;
  if (t.permission && !hasPermission(t.permission)) return null;
  return t;
}
