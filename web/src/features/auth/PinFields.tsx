import { Input, Typography } from 'antd';
import type { Rule } from 'antd/es/form';

/** PIN: yalnızca rakam, 6 hane. Asıl doğrulama sunucudadır; bunlar ipucudur. */
export const PIN_RULES: Rule[] = [
  { required: true, message: 'PIN zorunludur.' },
  { pattern: /^\d{6}$/, message: 'PIN 6 haneli ve yalnızca rakamlardan oluşmalıdır.' },
];

export const NATIONAL_ID_RULES: Rule[] = [
  { required: true, message: 'TC kimlik no zorunludur.' },
  { pattern: /^\d{11}$/, message: 'TC kimlik no 11 haneli olmalıdır.' },
];

const digitsOnly = (v: string) => v.replace(/\D/g, '');

export function PinInput({
  value,
  onChange,
  ...rest
}: {
  value?: string;
  onChange?: (value: string) => void;
  autoComplete?: string;
  placeholder?: string;
  id?: string;
}) {
  return (
    <Input.Password
      {...rest}
      value={value}
      onChange={(e) => onChange?.(digitsOnly(e.target.value))}
      maxLength={6}
      inputMode="numeric"
    />
  );
}

export function NationalIdInput({
  value,
  onChange,
  ...rest
}: {
  value?: string;
  onChange?: (value: string) => void;
  id?: string;
}) {
  return (
    <Input
      {...rest}
      value={value}
      onChange={(e) => onChange?.(digitsOnly(e.target.value))}
      maxLength={11}
      inputMode="numeric"
      autoComplete="username"
    />
  );
}

export function PinRulesHint() {
  return (
    <Typography.Paragraph type="secondary" style={{ fontSize: 12 }}>
      PIN 6 haneli rakamlardan oluşur. Kolay tahmin edilen PIN&apos;ler (111111, 123456, doğum yılı
      gibi) ve TC kimlik no ya da telefon numaranızın parçaları kabul edilmez.
    </Typography.Paragraph>
  );
}
