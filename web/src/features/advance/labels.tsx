import { Tag } from 'antd';
import type { AdvanceRequestDto, AdvanceStatus } from '../../api/generated/model';

export const ADVANCE_STATUS_LABEL: Record<AdvanceStatus, string> = {
  Requested: 'Beklemede',
  Approved: 'Onaylı (ödenmedi)',
  Rejected: 'Reddedildi',
  Paid: 'Ödendi',
  Cancelled: 'İptal edildi',
  Expired: 'Süresi doldu',
  Reversed: 'Ödeme geri alındı',
};

const COLORS: Record<AdvanceStatus, string> = {
  Requested: 'gold',
  Approved: 'blue',
  Rejected: 'red',
  Paid: 'green',
  Cancelled: 'default',
  Expired: 'default',
  Reversed: 'orange',
};

export const ADVANCE_STATUS_OPTIONS = (Object.keys(ADVANCE_STATUS_LABEL) as AdvanceStatus[]).map(
  (value) => ({ value, label: ADVANCE_STATUS_LABEL[value] }),
);

/** Durum etiketi; onaylı ama süresi dolmuş (iptal işi henüz çalışmamış) avans ayrıca belirtilir. */
export function AdvanceStatusTag({ request }: { request: AdvanceRequestDto }) {
  if (request.status === 'Approved' && request.isExpiredNow) {
    return <Tag color="default">Süresi doldu</Tag>;
  }
  return <Tag color={COLORS[request.status]}>{ADVANCE_STATUS_LABEL[request.status]}</Tag>;
}

export function SelfApprovedTag({ request }: { request: AdvanceRequestDto }) {
  return request.selfApproved ? <Tag color="volcano">Kendi talebini onayladı</Tag> : null;
}
