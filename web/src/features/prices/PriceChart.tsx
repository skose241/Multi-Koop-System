import { Line } from '@ant-design/charts';
import dayjs from 'dayjs';

export interface PricePoint {
  date: Date;
  price: number;
}

/** Fiyat geçmişi basamaklı çizgi grafiği (yalnızca fiyat sayfasında, tembel yüklenir). */
export default function PriceChart({ data, unit }: { data: PricePoint[]; unit: string }) {
  return (
    <Line
      data={data}
      xField="date"
      yField="price"
      shapeField="hv"
      height={300}
      scale={{ x: { type: 'time' }, y: { nice: true } }}
      axis={{
        x: { labelFormatter: (d: Date) => dayjs(d).format('DD.MM.YYYY') },
        y: { title: `TL/${unit}` },
      }}
      point={{ sizeField: 4 }}
      tooltip={{
        title: (d: PricePoint) => dayjs(d.date).format('DD.MM.YYYY'),
        items: [{ channel: 'y', name: 'Fiyat', valueFormatter: (v: number) => `${v} TL/${unit}` }],
      }}
    />
  );
}
