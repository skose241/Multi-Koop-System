import { Notice } from '../../components/Notice';

export const VET_FEE_NOTE = 'Veteriner ücreti süt kazancından kesilmez; veterinere elden ödenir.';

export function VetFeeNote() {
  return <Notice kind="info">{VET_FEE_NOTE}</Notice>;
}
