import { Column } from '@ant-design/charts';

export interface IncomePoint {
  period: string;
  kind: string;
  amount: number;
}

/** Hizmet/ilaç gelir grafiği (yalnızca gelir sayfasında, tembel yüklenir). */
export default function IncomeChart({ data }: { data: IncomePoint[] }) {
  return (
    <Column
      data={data}
      xField="period"
      yField="amount"
      colorField="kind"
      stack
      height={300}
      axis={{ y: { title: 'TL' } }}
      tooltip={{
        items: [{ channel: 'y', valueFormatter: (v: number) => `${v.toLocaleString('tr-TR')} TL` }],
      }}
    />
  );
}
