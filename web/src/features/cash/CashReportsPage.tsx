import { Alert, Card, DatePicker, Select, Space, Table } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useListCashDays } from '../../api/generated/endpoints/kasa/kasa';
import type { CashDayDto, CashDayStatus } from '../../api/generated/model';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDate, toNumber } from '../../lib/format';
import { DifferenceText } from './DaySummary';

const PAGE_SIZE = 31;

/** Kasa günleri raporu: tarih/durum süzgeci, günün özeti ve farklar. */
export default function CashReportsPage() {
  const [status, setStatus] = useState<CashDayStatus | undefined>(undefined);
  const [range, setRange] = useState<[string, string] | null>(null);
  const [page, setPage] = useState(1);
  const list = useListCashDays({
    page,
    pageSize: PAGE_SIZE,
    ...(status ? { status } : {}),
    ...(range ? { from: range[0], to: range[1] } : {}),
  });

  return (
    <Card title="Kasa raporları">
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <Space wrap>
          <DatePicker.RangePicker
            format="DD.MM.YYYY"
            aria-label="Tarih aralığı"
            onChange={(v) => {
              setRange(
                v && v[0] && v[1] ? [v[0].format('YYYY-MM-DD'), v[1].format('YYYY-MM-DD')] : null,
              );
              setPage(1);
            }}
          />
          <Select<CashDayStatus>
            allowClear
            placeholder="Durum"
            aria-label="Durum"
            style={{ width: 140 }}
            value={status}
            options={[
              { value: 'Open', label: 'Açık' },
              { value: 'Closed', label: 'Kapalı' },
            ]}
            onChange={(v) => {
              setStatus(v);
              setPage(1);
            }}
          />
        </Space>
        {list.error && <Alert type="error" showIcon title={describeError(list.error)} />}
        <Table<CashDayDto>
          rowKey="id"
          size="small"
          loading={list.isPending}
          dataSource={list.data?.data.items ?? []}
          locale={{ emptyText: 'Kasa günü yok' }}
          scroll={{ x: 'max-content' }}
          pagination={{
            current: page,
            pageSize: PAGE_SIZE,
            total: toNumber(list.data?.data.totalCount),
            showSizeChanger: false,
            onChange: setPage,
          }}
          columns={[
            {
              title: 'Gün',
              render: (_, d) => (
                <Link to={`/kasa/raporlar/${d.id}`}>
                  {formatDate(d.businessDate)} {d.status === 'Open' ? '(açık)' : ''}
                </Link>
              ),
            },
            {
              title: 'Açılış',
              align: 'right',
              render: (_, d) => <Money value={d.openingAmount} />,
            },
            {
              title: 'Açılış farkı',
              render: (_, d) => <DifferenceText value={d.openingDifference} />,
            },
            {
              title: 'Avans ödemeleri',
              align: 'right',
              render: (_, d) => <Money value={d.advancePayoutsTotal} />,
            },
            {
              title: 'Geri almalar',
              align: 'right',
              render: (_, d) => <Money value={d.advanceReversalsTotal} />,
            },
            {
              title: 'Elle giriş / çıkış',
              align: 'right',
              render: (_, d) => (
                <span>
                  <Money value={d.manualInTotal} /> / <Money value={d.manualOutTotal} />
                </span>
              ),
            },
            {
              title: 'Beklenen',
              align: 'right',
              render: (_, d) => <Money value={d.expectedAmount} />,
            },
            {
              title: 'Sayılan',
              align: 'right',
              render: (_, d) =>
                d.countedAmount === null ? '-' : <Money value={d.countedAmount} />,
            },
            { title: 'Kapanış farkı', render: (_, d) => <DifferenceText value={d.difference} /> },
          ]}
        />
      </Space>
    </Card>
  );
}
