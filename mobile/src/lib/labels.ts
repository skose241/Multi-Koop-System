import type {
  AnimalSex,
  AnimalSpecies,
  AnimalStatus,
  LedgerPaymentMethod,
  LedgerUnit,
  VetCheckKind,
  VetItemKind,
  VetPaymentStatus,
  VetUnit,
} from '../api/generated/model';

type Labels<T extends string> = Record<T, string>;

const find = <T extends string>(map: Labels<T>, v: string | null | undefined): string =>
  (v && (map as Record<string, string>)[v]) || v || '-';

export const ANIMAL_STATUSES: { value: AnimalStatus; label: string }[] = [
  { value: 'Active', label: 'Aktif' },
  { value: 'Sold', label: 'Satıldı' },
  { value: 'Dead', label: 'Öldü' },
  { value: 'Slaughtered', label: 'Kesildi' },
];

const SPECIES: Labels<AnimalSpecies> = {
  Cattle: 'Sığır',
  Sheep: 'Koyun',
  Goat: 'Keçi',
  Buffalo: 'Manda',
  Horse: 'At',
  Other: 'Diğer',
};
const SEX: Labels<AnimalSex> = { Female: 'Dişi', Male: 'Erkek', Unknown: 'Bilinmiyor' };
const STATUS: Labels<AnimalStatus> = {
  Active: 'Aktif',
  Sold: 'Satıldı',
  Dead: 'Öldü',
  Slaughtered: 'Kesildi',
};
const ITEM_KIND: Labels<VetItemKind> = { Service: 'Hizmet', Medicine: 'İlaç' };
const VET_UNIT: Labels<VetUnit> = {
  Service: 'hizmet',
  Package: 'paket',
  Dose: 'doz',
  Ml: 'ml',
  Piece: 'adet',
  Gram: 'g',
};
const CHECK_KIND: Labels<Exclude<VetCheckKind, null>> = {
  Checkup: 'Kontrol',
  NextDose: 'Sonraki doz',
  Vaccination: 'Aşı',
  Other: 'Diğer',
};
const PAYMENT_STATUS: Labels<VetPaymentStatus> = {
  Unpaid: 'Ödenmedi',
  Partial: 'Kısmen ödendi',
  Paid: 'Ödendi',
};
const LEDGER_UNIT: Labels<Exclude<LedgerUnit, null>> = {
  Bag: 'çuval',
  Package: 'paket',
  Hour: 'saat',
  Kg: 'kg',
};

export const speciesLabel = (v: string) => find(SPECIES, v);
export const sexLabel = (v: string) => find(SEX, v);
export const animalStatusLabel = (v: string) => find(STATUS, v);
export const itemKindLabel = (v: string) => find(ITEM_KIND, v);
export const vetUnitLabel = (v: string) => find(VET_UNIT, v);
export const checkKindLabel = (v: string | null | undefined) => find(CHECK_KIND, v);
export const paymentStatusLabel = (v: string) => find(PAYMENT_STATUS, v);
export const ledgerUnitLabel = (v: LedgerUnit | string | undefined) =>
  v ? find(LEDGER_UNIT, v) : '';

export function paymentMethodLabel(method: LedgerPaymentMethod | undefined | null): string {
  if (method === 'Cash') return 'Nakit';
  if (method === 'Bank') return 'Banka';
  return '';
}

const MODULE: Record<string, string> = {
  Milk: 'Süt',
  Shop: 'Alışveriş',
  Advance: 'Avans',
  Feed: 'Yem',
  Goods: 'Gübre/İlaç',
  Water: 'Su',
  Machine: 'Makine',
};
export const moduleLabel = (code: string) => MODULE[code] ?? code;

export function sessionLabel(session: string): string {
  return session === 'Morning' ? 'Sabah' : session === 'Evening' ? 'Akşam' : session;
}
export function sourceLabel(source: string): string {
  return source === 'Device' ? 'Cihaz' : source === 'Manual' ? 'Elle giriş' : source;
}

/** Bakiye: pozitif = hane alacaklı (kooperatif haneye borçlu), negatif = hane borçlu. Renge değil YAZIYA güvenilir. */
export type BalanceKind = 'credit' | 'debit' | 'zero';
export function balanceKind(value: number | string | null | undefined): BalanceKind {
  const n = Number(value);
  return !Number.isFinite(n) || n === 0 ? 'zero' : n > 0 ? 'credit' : 'debit';
}
export const BALANCE_WORD: Record<BalanceKind, string> = {
  credit: 'Alacağınız var',
  debit: 'Borcunuz var',
  zero: 'Bakiye yok',
};
export const BALANCE_HINT: Record<BalanceKind, string> = {
  credit: 'Kooperatif size borçlu',
  debit: 'Siz kooperatife borçlusunuz',
  zero: '',
};
