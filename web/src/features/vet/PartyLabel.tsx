import { Tag } from 'antd';
import type { VetPartyDto } from '../../api/generated/model';

/** Müşteri adı: üye ise üye no, üye dışı ise etiket; telefon maskeliyse olduğu gibi (maskeli) gösterilir. */
export function PartyLabel({ party, showPhone }: { party: VetPartyDto; showPhone?: boolean }) {
  return (
    <span>
      {party.kind === 'Household' && party.memberNo ? `${party.memberNo} · ` : ''}
      {party.name} {party.kind === 'Customer' && <Tag>Üye dışı</Tag>}
      {!party.isActive && <Tag color="default">Pasif</Tag>}
      {showPhone && party.phone && <span style={{ color: '#8c8c8c' }}>{party.phone}</span>}
    </span>
  );
}
