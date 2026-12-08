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
