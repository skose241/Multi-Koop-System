import { PlusOutlined } from '@ant-design/icons';
import {
  Alert,
  Button,
  Card,
  Descriptions,
  Drawer,
  Input,
  Skeleton,
  Space,
  Switch,
  Table,
  Tabs,
  Tag,
} from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import {
  useGetVetCustomer,
  useListVetBalances,
  useListVetCustomers,
} from '../../api/generated/endpoints/veteriner/veteriner';
import type { VetBalanceDto, VetCustomerDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatDateTime, toNumber } from '../../lib/format';
import { CustomerFormModal } from './CustomerFormModal';
import { MoneyStat } from './MoneyStat';
import { PartyLabel } from './PartyLabel';

export default function CustomersPage() {
  return (
    <Card title="Müşteriler">
      <Tabs
        items={[
          { key: 'customers', label: 'Üye dışı müşteriler', children: <CustomerList /> },
          { key: 'balances', label: 'Borç / ödeme özeti', children: <BalanceList /> },
        ]}
      />
    </Card>
  );
}

const PAGE_SIZE = 20;

function CustomerList() {
  const [search, setSearch] = useState('');
  const [inactive, setInactive] = useState(false);
  const [page, setPage] = useState(1);
  const [createOpen, setCreateOpen] = useState(false);
  const [detailId, setDetailId] = useState<string | null>(null);
  const { data, isPending, error } = useListVetCustomers({
    page,
    pageSize: PAGE_SIZE,
    ...(search ? { search } : {}),
    ...(inactive ? { includeInactive: true } : {}),
  });

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Space wrap>
        <Input.Search
          allowClear
          placeholder="Ad, telefon ya da köy ile ara"
          style={{ width: 300 }}
          onSearch={(v) => {
            setSearch(v.trim());
            setPage(1);
          }}
        />
        <span>
          <Switch
            checked={inactive}
            aria-label="Pasifler dahil"
            onChange={(v) => {
              setInactive(v);
              setPage(1);
            }}
          />{' '}
          Pasifler dahil
        </span>
        <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreateOpen(true)}>
          Yeni müşteri
        </Button>
      </Space>
      <Alert
        type="info"
        showIcon
        title="Üye dışı müşterilerin sisteme girişi yoktur; kayıtları yalnızca siz görürsünüz. Telefon listede maskeli, ayrıntıda açık gösterilir."
      />
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      <Table<VetCustomerDto>
        rowKey="id"
        loading={isPending}
        dataSource={data?.data.items ?? []}
        locale={{ emptyText: 'Müşteri bulunamadı' }}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: toNumber(data?.data.totalCount),
          showSizeChanger: false,
          onChange: setPage,
        }}
        columns={[
          { title: 'Ad', dataIndex: 'name' },
          { title: 'Telefon', dataIndex: 'phone' },
          { title: 'Köy', dataIndex: 'village' },
          {
            title: 'Durum',
            render: (_, c) => (c.isActive ? <Tag color="green">Aktif</Tag> : <Tag>Pasif</Tag>),
          },
          {
            title: '',
            render: (_, c) => (
              <Button size="small" onClick={() => setDetailId(c.id)}>
                Ayrıntı
              </Button>
            ),
          },
        ]}
      />
      <CustomerFormModal open={createOpen} customer={null} onClose={() => setCreateOpen(false)} />
      <CustomerDetail id={detailId} onClose={() => setDetailId(null)} />
    </Space>
  );
}

function CustomerDetail({ id, onClose }: { id: string | null; onClose: () => void }) {
  const [editing, setEditing] = useState(false);
  const { data, isPending, error } = useGetVetCustomer(id ?? '', {
    query: { enabled: id !== null },
  });
  const c = data?.data;
  return (
    <Drawer
      open={id !== null}
      onClose={onClose}
      title="Müşteri ayrıntısı"
      size={440}
      destroyOnHidden
    >
      {isPending && id !== null && <Skeleton active />}
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      {c && (
        <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
          <Descriptions column={1} bordered size="small">
            <Descriptions.Item label="Ad">{c.name}</Descriptions.Item>
            <Descriptions.Item label="Telefon">{c.phone}</Descriptions.Item>
            <Descriptions.Item label="Köy">{c.village ?? '-'}</Descriptions.Item>
            <Descriptions.Item label="Not">{c.note ?? '-'}</Descriptions.Item>
            <Descriptions.Item label="Durum">{c.isActive ? 'Aktif' : 'Pasif'}</Descriptions.Item>
            <Descriptions.Item label="Kayıt">{formatDateTime(c.createdAt)}</Descriptions.Item>
          </Descriptions>
          <Button onClick={() => setEditing(true)}>Düzenle</Button>
          <CustomerFormModal
            open={editing}
            customer={c}
            onClose={() => setEditing(false)}
            onSaved={() => onClose()}
          />
        </Space>
      )}
    </Drawer>
  );
}

function BalanceList() {
  const { hasPermission } = useAuth();
  const [search, setSearch] = useState('');
  const [onlyOutstanding, setOnlyOutstanding] = useState(false);
  const [page, setPage] = useState(1);
  const { data, isPending, error } = useListVetBalances({
    page,
    pageSize: PAGE_SIZE,
    ...(search ? { search } : {}),
    ...(onlyOutstanding ? { onlyOutstanding: true } : {}),
  });
  const b = data?.data;

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Space wrap>
        <Input.Search
          allowClear
          placeholder="Müşteri adı ya da üye no"
          style={{ width: 300 }}
          onSearch={(v) => {
            setSearch(v.trim());
            setPage(1);
          }}
        />
        <span>
          <Switch
            checked={onlyOutstanding}
            aria-label="Yalnızca borcu olanlar"
            onChange={(v) => {
              setOnlyOutstanding(v);
              setPage(1);
            }}
          />{' '}
          Yalnızca borcu olanlar
        </span>
      </Space>
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      {b && (
        <Space size="large" wrap>
          <MoneyStat title="Toplam işlem" value={b.totalBilled} />
          <MoneyStat title="Tahsil edilen" value={b.totalPaid} />
          <MoneyStat title="Açık borç" value={b.totalOutstanding} />
        </Space>
      )}
      <Table<VetBalanceDto>
        rowKey={(r) => r.customer.householdId ?? r.customer.customerId ?? r.customer.name}
        loading={isPending}
        dataSource={b?.items.items ?? []}
        locale={{ emptyText: 'Kayıt bulunamadı' }}
        scroll={{ x: 'max-content' }}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: toNumber(b?.items.totalCount),
          showSizeChanger: false,
          onChange: setPage,
        }}
        columns={[
          { title: 'Müşteri', render: (_, r) => <PartyLabel party={r.customer} /> },
          { title: 'İşlem', align: 'right', render: (_, r) => toNumber(r.recordCount) },
          { title: 'Toplam', align: 'right', render: (_, r) => <Money value={r.billed} /> },
          { title: 'Ödenen', align: 'right', render: (_, r) => <Money value={r.paid} /> },
          { title: 'Kalan', align: 'right', render: (_, r) => <Money value={r.outstanding} /> },
          { title: 'Son işlem', render: (_, r) => formatDate(r.lastRecordAt) },
          { title: 'Son ödeme', render: (_, r) => formatDate(r.lastPaymentAt) },
          {
            title: '',
            render: (_, r) =>
              hasPermission(P.VetMarkPaid) && toNumber(r.outstanding) > 0 ? (
                <Link
                  to="/veteriner/odemeler"
                  state={{
                    party: {
                      kind: r.customer.kind,
                      id: r.customer.householdId ?? r.customer.customerId,
                      label: r.customer.name,
                    },
                  }}
                >
                  Ödeme al
                </Link>
              ) : null,
          },
        ]}
      />
    </Space>
  );
}
