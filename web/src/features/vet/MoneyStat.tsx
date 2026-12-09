import { Statistic } from 'antd';
import { formatMoney } from '../../lib/format';

/** Başlıklı tutar kutusu (Türkçe biçim; yalnızca görüntü). */
export function MoneyStat({
  title,
  value,
}: {
  title: string;
  value: number | string | null | undefined;
}) {
  return <Statistic title={title} value={formatMoney(value)} />;
}
