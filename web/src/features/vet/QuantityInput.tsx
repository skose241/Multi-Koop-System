import { Input } from 'antd';
import { parseMoney, prettyMoney } from '../../lib/moneyInput';
import { QUANTITY_LIMITS } from './vetMath';

/** Miktar girişi (Türkçe biçim, en çok 3 ondalık). Gönderirken `parseMoney(…, QUANTITY_LIMITS)` kullanılır. */
export function QuantityInput({
  value,
  onChange,
  suffix,
  'aria-label': ariaLabel,
  width = 140,
}: {
  value?: string;
  onChange?: (v: string) => void;
  suffix?: string;
  'aria-label'?: string;
  width?: number;
}) {
  return (
    <Input
      inputMode="decimal"
      style={{ width }}
      suffix={suffix}
      aria-label={ariaLabel}
      value={value}
      onChange={(e) => onChange?.(e.target.value)}
      onBlur={() => value && onChange?.(prettyMoney(value, QUANTITY_LIMITS))}
    />
  );
}

export const quantityError = (v: string | undefined): string | null => {
  const r = parseMoney(v, QUANTITY_LIMITS);
  return r.ok ? null : r.error;
};
