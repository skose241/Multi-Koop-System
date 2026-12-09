import { Alert, Card, Input, Select, Space, Table } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useListHouseholdBalances } from '../../api/generated/endpoints/cari-hesap/cari-hesap';
import { useListPeriods } from '../../api/generated/endpoints/hakedis/hakedis';
import type { HouseholdBalanceRowDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { SETTLEMENT_VIEW_ANY } from '../../auth/permissions';
import { BalanceTag, Money, SignedMoney } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { toNumber } from '../../lib/format';
import { periodLabel } from '../../lib/period';

const PAGE_SIZE = 20;

export default function BalancesPage() {
  const { hasAnyPermission } = useAuth();
  const [search, setSearch] = useState('');
  const [periodId, setPeriodId] = useState<string | undefined>(undefined);
  const [page, setPage] = useState(1);
  const periods = useListPeriods({ query: { enabled: hasAnyPermission(SETTLEMENT_VIEW_ANY) } });
  const { data, isPending, error } = useListHouseholdBalances({
    page,
    pageSize: PAGE_SIZE,
    ...(search ? { search } : {}),
    ...(periodId ? { periodId } : {}),
  });

  return (
    <Card title="Cari hesap bakiyeleri">
      <Space wrap style={{ marginBottom: 16 }}>
        <Input.Search
          allowClear
          placeholder="Üye no veya ad ile ara"
          style={{ width: 300 }}
          onSearch={(v) => {
            setSearch(v.trim());
            setPage(1);
          }}
        />
        <Select
          allowClear
          placeholder="Şimdiki dönem"
          style={{ minWidth: 280 }}
          value={periodId}
          aria-label="Dönem"
          loading={periods.isPending}
          options={(periods.data?.data ?? []).map((p) => ({
            value: p.period.id,
            label: `${periodLabel(p.period)}${p.isCurrent ? ' (şimdiki)' : p.period.status === 'Closed' ? ' (kapalı)' : ''}`,
          }))}
          onChange={(v: string | undefined) => {
            setPeriodId(v);
            setPage(1);
          }}
        />
      </Space>
      {error && (
        <Alert type="error" showIcon title={describeError(error)} style={{ marginBottom: 16 }} />
      )}
      <Table<HouseholdBalanceRowDto>
        rowKey={(r) => r.household.id}
        loading={isPending}
        dataSource={data?.data.items ?? []}
        locale={{ emptyText: 'Kayıt bulunamadı' }}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: toNumber(data?.data.totalCount),
          showSizeChanger: false,
          onChange: setPage,
        }}
        columns={[
          { title: 'Üye no', dataIndex: ['household', 'memberNo'], width: 110 },
          {
            title: 'Hane',
            render: (_, r) => (
              <Link to={`/cari-hesap/${r.household.id}`}>{r.household.displayName}</Link>
            ),
          },
          {
            title: 'Devir / açılış',
            align: 'right',
            render: (_, r) => <SignedMoney value={r.summary.carryIn} />,
          },
          {
            title: 'Süt alacağı',
            align: 'right',
            render: (_, r) => <Money value={r.summary.milkEarnings} />,
          },
          {
            title: 'Kesintiler',
            align: 'right',
            render: (_, r) => <Money value={r.summary.deductions} />,
          },
          {
            title: 'Ödemeler',
            align: 'right',
            render: (_, r) => <Money value={r.summary.payouts} />,
          },
          {
            title: 'Bakiye',
            align: 'right',
            render: (_, r) => (
              <Space size={4}>
                <BalanceTag value={r.summary.closingBalance} />
                <SignedMoney value={r.summary.closingBalance} strong />
              </Space>
            ),
          },
        ]}
      />
    </Card>
  );
}
