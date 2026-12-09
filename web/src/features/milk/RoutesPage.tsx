import { PlusOutlined } from '@ant-design/icons';
import { Alert, App, Button, Card, Form, Input, Modal, Table, Tag } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { ApiError } from '../../api/errors';
import {
  useCreateMilkRoute,
  useListMilkRoutes,
} from '../../api/generated/endpoints/süt-takip/süt-takip';
import type { RouteSummaryDto } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { formatQuantity } from '../../lib/format';
import { applyFieldErrors } from '../../lib/formErrors';
import { invalidateByPrefix } from '../../lib/queryHelpers';

export const routeNameRules = [
  { required: true, whitespace: true, message: 'Güzergah adı zorunludur.' },
  { max: 100, message: 'Güzergah adı en çok 100 karakter olabilir.' },
];

/** Güzergah listesi, oluşturma. Hane/toplayıcı ve ad düzenleme ayrıntı sayfasındadır. */
export default function RoutesPage() {
  const { data, isPending, error } = useListMilkRoutes();
  const [createOpen, setCreateOpen] = useState(false);

  return (
    <Card
      title="Süt güzergahları"
      extra={
        <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreateOpen(true)}>
          Yeni güzergah
        </Button>
      }
    >
      {error && (
        <Alert type="error" showIcon title={describeError(error)} style={{ marginBottom: 16 }} />
      )}
      <Table<RouteSummaryDto>
        rowKey="id"
        loading={isPending}
        pagination={false}
        dataSource={data?.data ?? []}
        locale={{ emptyText: 'Henüz güzergah yok' }}
        columns={[
          { title: 'Güzergah', dataIndex: 'name' },
          {
            title: 'Durum',
            dataIndex: 'isActive',
            render: (v: boolean) => (v ? <Tag color="green">Aktif</Tag> : <Tag>Pasif</Tag>),
          },
          {
            title: 'Hane sayısı',
            dataIndex: 'householdCount',
            render: (v: number | string) => formatQuantity(v),
          },
          {
            title: 'Toplayıcılar',
            render: (_, r) =>
              r.collectors.length > 0 ? r.collectors.map((c) => c.fullName).join(', ') : '-',
          },
          { title: '', render: (_, r) => <Link to={`/sut/guzergahlar/${r.id}`}>Düzenle</Link> },
        ]}
      />
      <CreateRouteModal open={createOpen} onClose={() => setCreateOpen(false)} />
    </Card>
  );
}

function CreateRouteModal({ open, onClose }: { open: boolean; onClose: () => void }) {
  const [form] = Form.useForm<{ name: string }>();
  const client = useQueryClient();
  const navigate = useNavigate();
  const { message } = App.useApp();
  const create = useCreateMilkRoute();
  const [error, setError] = useState<string | null>(null);

  const onFinish = async (values: { name: string }) => {
    setError(null);
    try {
      const res = await create.mutateAsync({ data: { name: values.name.trim() } });
      void message.success('Güzergah oluşturuldu.');
      await invalidateByPrefix(client, '/api/milk/routes');
      form.resetFields();
      onClose();
      void navigate(`/sut/guzergahlar/${res.data.id}`);
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    }
  };

  return (
    <Modal
      open={open}
      title="Yeni güzergah"
      okText="Oluştur"
      cancelText="Vazgeç"
      confirmLoading={create.isPending}
      onCancel={onClose}
      onOk={() => form.submit()}
      destroyOnHidden
    >
      <Form form={form} layout="vertical" onFinish={(v) => void onFinish(v)}>
        <Form.Item name="name" label="Güzergah adı" rules={routeNameRules}>
          <Input maxLength={100} autoFocus />
        </Form.Item>
        {error && <Alert type="error" showIcon title={error} />}
      </Form>
    </Modal>
  );
}
