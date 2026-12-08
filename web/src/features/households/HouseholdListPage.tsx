import { PlusOutlined } from '@ant-design/icons';
import { Alert, Button, Card, Input, Select, Space, Table, Tag } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useListHouseholds } from '../../api/generated/endpoints/haneler/haneler';
import type { HouseholdDto, HouseholdStatus } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { describeError } from '../../lib/errorMessages';
import { toNumber } from '../../lib/format';
import { HouseholdFormModal } from './HouseholdFormModal';
import { channelLabel, statusLabel } from './labels';

const PAGE_SIZE = 20;

export default function HouseholdListPage() {
  const { hasPermission } = useAuth();
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState<HouseholdStatus | undefined>(undefined);
  const [page, setPage] = useState(1);
  const [createOpen, setCreateOpen] = useState(false);

  const { data, isPending, error } = useListHouseholds({
    page,
    pageSize: PAGE_SIZE,
    ...(search ? { search } : {}),
    ...(status ? { status } : {}),
  });

  return (
    <Card
      title="Haneler / Üyeler"
      extra={
        hasPermission(P.HouseholdsManage) && (
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreateOpen(true)}>
            Yeni hane
          </Button>
        )
      }
    >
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
          placeholder="Durum"
          style={{ width: 140 }}
          value={status}
          onChange={(v: HouseholdStatus | undefined) => {
            setStatus(v);
            setPage(1);
          }}
          options={[
            { value: 'Active', label: 'Aktif' },
            { value: 'Inactive', label: 'Pasif' },
          ]}
        />
      </Space>
      {error && (
        <Alert type="error" showIcon message={describeError(error)} style={{ marginBottom: 16 }} />
      )}
      <Table<HouseholdDto>
        rowKey="id"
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
          { title: 'Üye no', dataIndex: 'memberNo' },
          {
            title: 'Hane adı',
            dataIndex: 'displayName',
            render: (v: string, r) => <Link to={`/haneler/${r.id}`}>{v}</Link>,
          },
          {
            title: 'Sorumlu',
            // Telefon/TC yalnızca tam görme izni olanlara dönüyor; yoksa sütun boş kalır.
            render: (_, r) =>
              r.responsible ? `${r.responsible.fullName} (${r.responsible.maskedNationalId})` : '-',
          },
          { title: 'Telefon', render: (_, r) => r.responsible?.phone ?? '-' },
          { title: 'Bildirim', render: (_, r) => channelLabel(r.notificationChannel) },
          {
            title: 'Durum',
            dataIndex: 'status',
            render: (s: HouseholdStatus) => (
              <Tag color={s === 'Active' ? 'green' : 'default'}>{statusLabel(s)}</Tag>
            ),
          },
        ]}
      />
      <HouseholdFormModal open={createOpen} onClose={() => setCreateOpen(false)} />
    </Card>
  );
}
