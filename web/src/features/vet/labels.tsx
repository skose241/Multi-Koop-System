import { Tag } from 'antd';
import type {
  AnimalSex,
  AnimalSpecies,
  AnimalStatus,
  VetCheckKind,
  VetItemKind,
  VetPaymentMethod,
  VetPaymentStatus,
  VetUnit,
} from '../../api/generated/model';

export const SPECIES: { value: AnimalSpecies; label: string }[] = [
  { value: 'Cattle', label: 'Sığır' },
  { value: 'Sheep', label: 'Koyun' },
  { value: 'Goat', label: 'Keçi' },
  { value: 'Buffalo', label: 'Manda' },
  { value: 'Horse', label: 'At' },
  { value: 'Other', label: 'Diğer' },
];

export const SEXES: { value: AnimalSex; label: string }[] = [
  { value: 'Female', label: 'Dişi' },
  { value: 'Male', label: 'Erkek' },
  { value: 'Unknown', label: 'Bilinmiyor' },
];

export const ANIMAL_STATUSES: { value: AnimalStatus; label: string }[] = [
  { value: 'Active', label: 'Aktif' },
  { value: 'Sold', label: 'Satıldı' },
  { value: 'Dead', label: 'Öldü' },
  { value: 'Slaughtered', label: 'Kesildi' },
];

export const ITEM_KINDS: { value: VetItemKind; label: string }[] = [
  { value: 'Service', label: 'Hizmet' },
  { value: 'Medicine', label: 'İlaç' },
];

export const UNITS: { value: VetUnit; label: string }[] = [
  { value: 'Service', label: 'Hizmet' },
  { value: 'Package', label: 'Paket' },
  { value: 'Dose', label: 'Doz' },
  { value: 'Ml', label: 'ml' },
  { value: 'Piece', label: 'Adet' },
  { value: 'Gram', label: 'g' },
];

/** Hizmet kalemi yalnızca "Hizmet" birimiyle, ilaç diğer birimlerle kullanılır (sunucu kuralı). */
export const MEDICINE_UNITS = UNITS.filter((u) => u.value !== 'Service');

export const CHECK_KINDS: { value: Exclude<VetCheckKind, null>; label: string }[] = [
  { value: 'Checkup', label: 'Kontrol' },
  { value: 'NextDose', label: 'Sonraki doz' },
  { value: 'Vaccination', label: 'Aşı' },
  { value: 'Other', label: 'Diğer' },
];

export const PAYMENT_STATUSES: { value: VetPaymentStatus; label: string }[] = [
  { value: 'Unpaid', label: 'Ödenmedi' },
  { value: 'Partial', label: 'Kısmen ödendi' },
  { value: 'Paid', label: 'Ödendi' },
];

export const PAYMENT_METHODS: { value: VetPaymentMethod; label: string }[] = [
  { value: 'Cash', label: 'Nakit' },
  { value: 'BankTransfer', label: 'Havale/EFT' },
  { value: 'Other', label: 'Diğer' },
];

const find = <T extends { value: string; label: string }>(
  list: T[],
  v: string | null | undefined,
) => list.find((x) => x.value === v)?.label ?? v ?? '-';

export const speciesLabel = (v: string) => find(SPECIES, v);
export const sexLabel = (v: string) => find(SEXES, v);
export const animalStatusLabel = (v: string) => find(ANIMAL_STATUSES, v);
export const itemKindLabel = (v: string) => find(ITEM_KINDS, v);
export const unitLabel = (v: string) => find(UNITS, v);
export const checkKindLabel = (v: string | null | undefined) => find(CHECK_KINDS, v);
export const paymentMethodLabel = (v: string) => find(PAYMENT_METHODS, v);
export const paymentStatusLabel = (v: string) => find(PAYMENT_STATUSES, v);

const STATUS_COLOR: Record<string, string> = { Unpaid: 'red', Partial: 'orange', Paid: 'green' };

export function PaymentStatusTag({ status }: { status: VetPaymentStatus | string }) {
  return <Tag color={STATUS_COLOR[status]}>{paymentStatusLabel(status)}</Tag>;
}

export function AnimalStatusTag({ status }: { status: AnimalStatus | string }) {
  return <Tag color={status === 'Active' ? 'green' : 'default'}>{animalStatusLabel(status)}</Tag>;
}
