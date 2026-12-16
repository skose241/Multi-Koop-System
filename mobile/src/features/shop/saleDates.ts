import { addDays, formatTurkeyDate } from '../../lib/turkeyTime';

/** Mobilde veresiye tarihi: bugün ve en çok 2 gün öncesi (Türkiye günü). Daha eskisini muhasebe web panelinden girer. */
export const MAX_SALE_BACKDATE_DAYS = 2;

const NAMES = ['Bugün', 'Dün', '2 gün önce'];

export interface SaleDateOption {
  daysBack: number;
  /** `YYYY-MM-DD` */
  date: string;
  label: string;
  /** `gg.aa.yyyy` */
  text: string;
}

export function saleDateOptions(today: string): SaleDateOption[] {
  return NAMES.map((name, daysBack) => {
    const date = addDays(today, -daysBack);
    return { daysBack, date, label: name, text: formatTurkeyDate(date) };
  });
}

/**
 * Seçenek listesi: bugünden 2 güne kadar; seçili gün (mutlak gün) gece yarısından sonra bu aralığın dışına düştüyse
 * sessizce başka güne kaymaz, ayrıca gösterilir (sunucu 2 günden eskiyi reddeder ve nedenini söyler).
 */
export function saleDateChoices(today: string, selectedDay: string): SaleDateOption[] {
  const options = saleDateOptions(today);
  if (options.some((o) => o.date === selectedDay)) return options;
  return [
    ...options,
    { daysBack: -1, date: selectedDay, label: 'Seçilen gün', text: formatTurkeyDate(selectedDay) },
  ];
}

/** Sunucunun `ShopRules.NormalizeReceiptNo` kuralı: kırp, iç boşlukları tek boşluğa indir, büyük harfe çevir; boşsa ''. */
export function normalizeReceiptNo(value: string): string {
  return value.split(/\s+/).filter(Boolean).join(' ').toUpperCase();
}
