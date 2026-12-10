import { Alert, Card, DatePicker, Segmented, Skeleton, Space, Statistic, Table } from 'antd';
import dayjs from 'dayjs';
import { lazy, Suspense, useState } from 'react';
import { useGetVetIncomeReport } from '../../api/generated/endpoints/veteriner/veteriner';
import type { VetIncomeGroupBy, VetIncomeRowDto } from '../../api/generated/model';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDate, toNumber } from '../../lib/format';
import { inTurkey, turkeyToday } from '../../lib/turkeyTime';
import { MoneyStat } from './MoneyStat';

// Grafik kütüphanesi ağırdır: yalnızca bu sayfada, veri gelince yüklenir (ana pakete girmez).
const IncomeChart = lazy(() => import('./IncomeChart'));

const MAX_DAYS = 731;

function periodText(start: string, groupBy: VetIncomeGroupBy) {
  return groupBy === 'Month' ? dayjs(start).format('MM.YYYY') : formatDate(start);
}

export default function IncomePage() {
  const today = turkeyToday();
  const [range, setRange] = useState<[string, string]>([
    inTurkey().startOf('month').format('YYYY-MM-DD'),
    today,
  ]);
  const [groupBy, setGroupBy] = useState<VetIncomeGroupBy>('Day');
  const tooLong = dayjs(range[1]).diff(dayjs(range[0]), 'day') + 1 > MAX_DAYS;
  const { data, isPending, error } = useGetVetIncomeReport(
    { from: range[0], to: range[1], groupBy },
    { query: { enabled: !tooLong } },
  );
  const report = data?.data;
  const chartData = (report?.rows ?? []).flatMap((r) => [
    {
      period: periodText(r.periodStart, groupBy),
      kind: 'Hizmet',
      amount: toNumber(r.serviceTotal),
    },
    { period: periodText(r.periodStart, groupBy), kind: 'İlaç', amount: toNumber(r.medicineTotal) },
  ]);

  return (
    <Card title="Gelir takibi">
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <Space wrap>
          <DatePicker.RangePicker
            allowClear={false}
            format="DD.MM.YYYY"
            aria-label="Tarih aralığı"
            value={[dayjs(range[0]), dayjs(range[1])]}
            presets={[
              {
                label: 'Bu ay',
                value: [inTurkey().startOf('month'), dayjs(today)],
              },
              {
                label: 'Geçen ay',
                value: [
                  inTurkey().subtract(1, 'month').startOf('month'),
                  inTurkey().subtract(1, 'month').endOf('month'),
                ],
              },
              { label: 'Son 30 gün', value: [dayjs(today).subtract(29, 'day'), dayjs(today)] },
              { label: 'Bu yıl', value: [inTurkey().startOf('year'), dayjs(today)] },
            ]}
            onChange={(v) => {
              if (v?.[0] && v[1]) setRange([v[0].format('YYYY-MM-DD'), v[1].format('YYYY-MM-DD')]);
            }}
          />
          <Segmented<VetIncomeGroupBy>
            options={[
              { value: 'Day', label: 'Günlük' },
              { value: 'Month', label: 'Aylık' },
            ]}
            value={groupBy}
            onChange={setGroupBy}
          />
        </Space>
        {tooLong && (
          <Alert type="warning" showIcon title="Tarih aralığı en fazla 731 gün olabilir." />
        )}
        {error && <Alert type="error" showIcon title={describeError(error)} />}
        {report && (
          <>
            <Space size="large" wrap data-testid="income-totals">
              <Statistic title="İşlem sayısı" value={toNumber(report.totals.recordCount)} />
              <MoneyStat title="Hizmet" value={report.totals.serviceTotal} />
              <MoneyStat title="İlaç" value={report.totals.medicineTotal} />
              <MoneyStat title="Toplam" value={report.totals.total} />
              <MoneyStat title="Tahsil edilen" value={report.totals.collected} />
              <MoneyStat title="Bekleyen" value={report.totals.pending} />
              <MoneyStat title="Dönemde alınan nakit" value={report.totals.cashReceived} />
            </Space>
            <Alert
              type="info"
              showIcon
              title="Tahsil edilen/bekleyen, dönemdeki işlemlerin ödenen/ödenmeyen kısmıdır. Dönemde alınan nakit ise o tarihlerde alınan ödemelerdir (önceki dönemin işlemlerine ait olabilir). İptal edilen işlem ve ödemeler sayılmaz."
            />
            {chartData.length > 0 && (
              <Suspense fallback={<Skeleton active />}>
                <IncomeChart data={chartData} />
              </Suspense>
            )}
            <Table<VetIncomeRowDto>
              rowKey="periodStart"
              size="small"
              pagination={false}
              dataSource={report.rows}
              locale={{ emptyText: 'Bu aralıkta kayıt yok' }}
              scroll={{ x: 'max-content' }}
              columns={[
                { title: 'Dönem', render: (_, r) => periodText(r.periodStart, groupBy) },
                { title: 'İşlem', align: 'right', render: (_, r) => toNumber(r.recordCount) },
                {
                  title: 'Hizmet',
                  align: 'right',
                  render: (_, r) => <Money value={r.serviceTotal} />,
                },
                {
                  title: 'İlaç',
                  align: 'right',
                  render: (_, r) => <Money value={r.medicineTotal} />,
                },
                { title: 'Toplam', align: 'right', render: (_, r) => <Money value={r.total} /> },
                {
                  title: 'Tahsil edilen',
                  align: 'right',
                  render: (_, r) => <Money value={r.collected} />,
                },
                {
                  title: 'Bekleyen',
                  align: 'right',
                  render: (_, r) => <Money value={r.pending} />,
                },
                {
                  title: 'Alınan nakit',
                  align: 'right',
                  render: (_, r) => <Money value={r.cashReceived} />,
                },
              ]}
            />
          </>
        )}
        {isPending && !tooLong && <Skeleton active />}
      </Space>
    </Card>
  );
}
