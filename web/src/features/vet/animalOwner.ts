import type { AnimalOwnerDto } from '../../api/generated/model';

/** Üye dışı müşterinin hayvanı başka veterinere görünürken `customerId`/`name` boş döner: salt okunur. */
export function isProtectedOwner(owner: AnimalOwnerDto): boolean {
  return owner.kind === 'Customer' && !owner.customerId;
}

export function ownerLabel(owner: AnimalOwnerDto): string {
  if (owner.kind === 'Household') {
    return owner.memberNo
      ? `${owner.memberNo} · ${owner.name ?? ''}`.trim()
      : (owner.name ?? 'Hane');
  }
  return owner.name ? `${owner.name} (üye dışı müşteri)` : 'Üye dışı müşteri';
}
