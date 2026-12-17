import type { LedgerPaymentMethod, LedgerUnit } from '../../api/generated/model';

export const UNIT_LABEL: Record<NonNullable<LedgerUnit>, string> = {
  Bag: 'çuval',
  Package: 'paket',
  Hour: 'saat',
  Kg: 'kg',
};

export function unitLabel(unit: LedgerUnit | undefined): string {
  return unit ? UNIT_LABEL[unit] : '';
}

export function paymentMethodLabel(method: LedgerPaymentMethod | undefined): string {
  if (method === 'Cash') return 'Nakit';
  if (method === 'Bank') return 'Banka';
  return '';
}

export const MODULE_LABEL: Record<string, string> = {
  Milk: 'Süt',
  Shop: 'Alışveriş',
  Advance: 'Avans',
  Feed: 'Yem',
  Goods: 'Gübre/İlaç',
  Water: 'Su',
  Machine: 'Makine',
};

export function moduleLabel(code: string): string {
  return MODULE_LABEL[code] ?? code;
}

/** Cari dökümde kaynak süzgeci (sunucudaki `source` değerleri). */
export const SOURCE_FILTER_OPTIONS = [
  { value: 'Milk', label: 'Süt' },
  { value: 'Shop', label: 'Veresiye alışveriş' },
  { value: 'Advance', label: 'Avans' },
  { value: 'Water', label: 'Su kullanımı' },
  { value: 'Machine', label: 'Makine hizmeti' },
  { value: 'Settlement', label: 'Hakediş / ödeme' },
  { value: 'OpeningBalance', label: 'Açılış bakiyesi' },
];

/** Kayıt etiketi: kaynak modüle göre ("Avans ödemesi", "Veresiye alışveriş"); yoksa null. */
export function sourceTagLabel(sourceModule: string): string | null {
  if (sourceModule === 'Advance') return 'Avans ödemesi';
  if (sourceModule === 'Shop') return 'Veresiye alışveriş';
  if (sourceModule === 'Water') return 'Su kullanımı';
  if (sourceModule === 'Machine') return 'Makine hizmeti';
  return null;
}
