import { Input } from 'antd';
import type { Rule } from 'antd/es/form';
import { KG_LIMITS, parseKg } from '../lib/kgInput';
import { prettyMoney } from '../lib/moneyInput';

/** Süt miktarı girişi (Türkçe biçim, en çok 3 ondalık). Form değeri yazılan metindir; gönderirken `parseKg` kullanılır. */
export function KgInput({
  value,
  onChange,
  onPressEnter,
  'aria-label': ariaLabel,
  width = 160,
  disabled,
  size,
}: {
  value?: string;
  onChange?: (v: string) => void;
  onPressEnter?: () => void;
  'aria-label'?: string;
  width?: number;
  disabled?: boolean;
  size?: 'small' | 'middle' | 'large';
}) {
  return (
    <Input
      inputMode="decimal"
      suffix="kg"
      style={{ width }}
      aria-label={ariaLabel}
      value={value}
      disabled={disabled}
      size={size}
      onChange={(e) => onChange?.(e.target.value)}
      onPressEnter={onPressEnter}
      onBlur={() => value && onChange?.(prettyMoney(value, KG_LIMITS))}
    />
  );
}

export const kgRule: Rule = {
  validator: (_, v: string | undefined) => {
    const r = parseKg(v);
    return r.ok ? Promise.resolve() : Promise.reject(new Error(r.error));
  },
};
