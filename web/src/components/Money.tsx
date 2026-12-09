import { Tag, Typography } from 'antd';
import { formatMoney, formatSignedMoney, toNumber } from '../lib/format';

export const CREDIT_COLOR = '#389e0d';
export const DEBIT_COLOR = '#cf1322';

/**
 * Bakiye/işaretli tutar: pozitif = hane alacaklı (kooperatif haneye borçlu), negatif = hane borçlu.
 * Renk ve işaret birlikte kullanılır (renk körlüğüne karşı yalnızca renge güvenilmez).
 */
export function SignedMoney({
  value,
  strong,
  className,
}: {
  value: number | string | undefined | null;
  strong?: boolean;
  className?: string;
}) {
  const n = toNumber(value);
  const color = n > 0 ? CREDIT_COLOR : n < 0 ? DEBIT_COLOR : undefined;
  return (
    <Typography.Text strong={strong} className={className} style={{ color, whiteSpace: 'nowrap' }}>
      {formatSignedMoney(value)}
    </Typography.Text>
  );
}

/** Düz tutar (işaretsiz). */
export function Money({ value }: { value: number | string | undefined | null }) {
  return <span style={{ whiteSpace: 'nowrap' }}>{formatMoney(value)}</span>;
}

/** "Alacak" / "Borç" etiketi (bakiye işaretine göre). */
export function BalanceTag({ value }: { value: number | string | undefined | null }) {
  const n = toNumber(value);
  if (n === 0) return <Tag>Bakiye yok</Tag>;
  return n > 0 ? <Tag color="green">Alacak</Tag> : <Tag color="red">Borç</Tag>;
}
