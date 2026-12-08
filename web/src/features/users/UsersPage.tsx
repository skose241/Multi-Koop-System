import { PlusOutlined } from '@ant-design/icons';
import { App, Alert, Button, Card, Input, Popconfirm, Space, Table, Tag } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import {
  useDeactivateUser,
  useListUsers,
  useReactivateUser,
} from '../../api/generated/endpoints/kimlik-ve-yetki/kimlik-ve-yetki';
import type { UserDto, UserStatus } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { describeError } from '../../lib/errorMessages';
import { toNumber } from '../../lib/format';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { CreateStaffModal } from './CreateStaffModal';
import { UserRolesModal } from './UserRolesModal';

const PAGE_SIZE = 20;

const STATUS: Record<UserStatus, { text: string; color: string }> = {
  NotActivated: { text: 'İlk giriş bekliyor', color: 'orange' },
  Active: { text: 'Aktif', color: 'green' },
  Inactive: { text: 'Pasif', color: 'default' },
};

export default function UsersPage() {
  const { hasPermission } = useAuth();
  const client = useQueryClient();
  const { message } = App.useApp();
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [rolesFor, setRolesFor] = useState<string | null>(null);
  const [createOpen, setCreateOpen] = useState(false);
  const { data, isPending, error } = useListUsers({
    page,
    pageSize: PAGE_SIZE,
    ...(search ? { search } : {}),
  });
  const canManage = hasPermission(P.UsersManage);
  const afterChange = () => invalidateByPrefix(client, '/api/users');
  const onError = (e: unknown) => void message.error(describeError(e));
  const deactivate = useDeactivateUser({
    mutation: {
      onSuccess: async () => {
        void message.success('Kullanıcı pasifleştirildi.');
        await afterChange();
      },
      onError,
    },
  });
  const reactivate = useReactivateUser({
    mutation: {
      onSuccess: async () => {
        void message.success('Kullanıcı yeniden aktifleştirildi.');
        await afterChange();
      },
      onError,
    },
  });
  const rolesUser = data?.data.items.find((u) => u.id === rolesFor) ?? null;

  return (
    <Card
      title="Kullanıcılar"
      extra={
        canManage && (
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreateOpen(true)}>
            Yeni personel
          </Button>
        )
      }
    >
      <Input.Search
        allowClear
        placeholder="Ad ile ara"
        style={{ width: 300, marginBottom: 16 }}
        onSearch={(v) => {
          setSearch(v.trim());
          setPage(1);
        }}
      />
      {error && (
        <Alert type="error" showIcon message={describeError(error)} style={{ marginBottom: 16 }} />
      )}
      <Table<UserDto>
        rowKey="id"
        loading={isPending}
        dataSource={data?.data.items ?? []}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: toNumber(data?.data.totalCount),
          showSizeChanger: false,
          onChange: setPage,
        }}
        columns={[
          { title: 'Ad soyad', dataIndex: 'fullName' },
          { title: 'TC kimlik no', dataIndex: 'maskedNationalId' },
          { title: 'Telefon', dataIndex: 'phone', render: (v: string | null) => v ?? '-' },
          {
            title: 'Üye no',
            dataIndex: 'householdMemberNo',
            render: (v: string | null) => v ?? '-',
          },
          {
            title: 'Durum',
            dataIndex: 'status',
            render: (s: UserStatus) => <Tag color={STATUS[s].color}>{STATUS[s].text}</Tag>,
          },
          {
            title: 'Roller',
            render: (_, u) =>
              u.roles.length === 0
                ? '-'
                : u.roles.map((r) => (
                    <Tag key={r.id} color={r.isFinancial ? 'gold' : undefined}>
                      {r.name}
                    </Tag>
                  )),
          },
          {
            title: '',
            align: 'right',
            render: (_, u) => (
              <Space>
                <Button size="small" onClick={() => setRolesFor(u.id)}>
                  Roller
                </Button>
                {canManage &&
                  (u.status === 'Inactive' ? (
                    <Button
                      size="small"
                      loading={reactivate.isPending}
                      onClick={() => reactivate.mutate({ id: u.id })}
                    >
                      Yeniden aktifleştir
                    </Button>
                  ) : (
                    <Popconfirm
                      title="Kullanıcı pasifleştirilsin mi?"
                      description="Oturumları kapanır ve giriş yapamaz."
                      okText="Pasifleştir"
                      cancelText="Vazgeç"
                      onConfirm={() => deactivate.mutate({ id: u.id })}
                    >
                      <Button size="small" danger>
                        Pasifleştir
                      </Button>
                    </Popconfirm>
                  ))}
              </Space>
            ),
          },
        ]}
      />
      <UserRolesModal user={rolesUser} onClose={() => setRolesFor(null)} />
      <CreateStaffModal open={createOpen} onClose={() => setCreateOpen(false)} />
    </Card>
  );
}
