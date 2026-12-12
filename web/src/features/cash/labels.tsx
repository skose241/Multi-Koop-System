import { Tag } from 'antd';
import type { CashMovementType } from '../../api/generated/model';

export const MOVEMENT_LABEL: Record<CashMovementType, string> = {
  AdvancePayout: 'Avans ödemesi',
  ManualIn: 'Elle giriş',
  ManualOut: 'Elle çıkış',
  AdvanceReversal: 'Avans ödemesi geri alındı',
};

export function MovementTypeTag({ type }: { type: CashMovementType }) {
  const color =
    type === 'ManualIn' || type === 'AdvanceReversal'
      ? 'green'
      : type === 'ManualOut'
        ? 'red'
        : 'orange';
  return <Tag color={color}>{MOVEMENT_LABEL[type]}</Tag>;
}
