import { Alert, Button, Card, Table, Tag } from 'antd';
import { useState } from 'react';
import { useListRoles } from '../../api/generated/endpoints/kimlik-ve-yetki/kimlik-ve-yetki';
import type { RoleDetailDto } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { RolePermissionsModal } from './RolePermissionsModal';

export default function RolesPage() {
  const { data, isPending, error } = useListRoles();
  const [editing, setEditing] = useState<RoleDetailDto | null>(null);
  // Kayıttan sonra güncel rolü listeden al (modal eski kopyayı göstermesin).
  const current = data?.data.find((r) => r.id === editing?.id) ?? editing;

  return (
    <Card title="Roller ve izin paketleri">
      {error && (
        <Alert type="error" showIcon message={describeError(error)} style={{ marginBottom: 16 }} />
      )}
      <Table<RoleDetailDto>
        rowKey="id"
        loading={isPending}
        pagination={false}
        dataSource={data?.data ?? []}
        columns={[
          { title: 'Rol', dataIndex: 'name' },
          {
            title: 'Tür',
            render: (_, r) => (
              <>
                {r.isSystem && <Tag>Sistem rolü</Tag>}
                {r.isFinancial && <Tag color="gold">Mali rol</Tag>}
              </>
            ),
          },
          { title: 'İzin sayısı', render: (_, r) => r.permissions.length },
          {
            title: '',
            align: 'right',
            render: (_, r) => (
              <Button size="small" onClick={() => setEditing(r)}>
                İzinleri düzenle
              </Button>
            ),
          },
        ]}
      />
      <RolePermissionsModal role={current} onClose={() => setEditing(null)} />
    </Card>
  );
}
