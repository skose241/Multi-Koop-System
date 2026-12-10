import { Input } from 'antd';
import type { Rule } from 'antd/es/form';
import { parseMoney, prettyMoney, type MoneyLimits } from '../lib/moneyInput';

/**
 * Para/fiyat girişi (Türkçe biçim). Form değeri kullanıcının yazdığı metindir; gönderirken `parseMoney` ile
 * noktalı string'e çevrilir. Doğrulama için `moneyRule` kullanılır, böylece belirsiz giriş alan hatası verir.
 */
export function MoneyInput({
  value,
  onChange,
  limits,
  'aria-label': ariaLabel,
  width = 200,
  disabled,
  size,
}: {
  value?: string;
  onChange?: (v: string) => void;
  limits: MoneyLimits;
  'aria-label'?: string;
  width?: number;
  disabled?: boolean;
  size?: 'small' | 'middle' | 'large';
}) {
  return (
    <Input
      inputMode="decimal"
      style={{ width }}
      disabled={disabled}
      size={size}
      aria-label={ariaLabel}
      value={value}
      onChange={(e) => onChange?.(e.target.value)}
      onBlur={() => value && onChange?.(prettyMoney(value, limits))}
    />
  );
}

export const moneyRule = (limits: MoneyLimits): Rule => ({
  validator: (_, v: string | undefined) => {
    const r = parseMoney(v, limits);
    return r.ok ? Promise.resolve() : Promise.reject(new Error(r.error));
  },
});
