import { App, Alert, Button, Form, Input, Modal, Select, Space } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import {
  useCreateHousehold,
  useUpdateHousehold,
} from '../../api/generated/endpoints/haneler/haneler';
import type { HouseholdDto } from '../../api/generated/model';
import { ApiError } from '../../api/errors';
import { NATIONAL_ID_RULES, NationalIdInput } from '../auth/PinFields';
import { applyFieldErrors } from '../../lib/formErrors';
import { describeError } from '../../lib/errorMessages';
import { invalidateByPrefix } from '../../lib/queryHelpers';

interface Values {
  memberNo: string;
  displayName: string;
  notificationChannel: 'App' | 'Sms';
  responsible: { fullName: string; nationalId: string; phone: string };
}

export const PHONE_RULES = [
  { required: true, message: 'Telefon zorunludur.' },
  { pattern: /^[+\d\s()-]{10,17}$/, message: 'Geçerli bir telefon numarası girin.' },
];

/** `household` verilirse düzenleme (yalnızca hane adı), verilmezse yeni hane ekleme. */
export function HouseholdFormModal({
  open,
  onClose,
  household,
}: {
  open: boolean;
  onClose: () => void;
  household?: HouseholdDto;
}) {
  return (
    <Modal
      open={open}
      title={household ? 'Haneyi düzenle' : 'Yeni hane'}
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      <HouseholdForm onClose={onClose} household={household} />
    </Modal>
  );
}

function HouseholdForm({ onClose, household }: { onClose: () => void; household?: HouseholdDto }) {
  const [form] = Form.useForm<Values>();
  const client = useQueryClient();
  const navigate = useNavigate();
  const { message } = App.useApp();
  const create = useCreateHousehold();
  const update = useUpdateHousehold();
  const [error, setError] = useState<string | null>(null);
  const editing = !!household;

  const onFinish = async (values: Values) => {
    setError(null);
    try {
      if (household) {
        await update.mutateAsync({ id: household.id, data: { displayName: values.displayName } });
        void message.success('Hane güncellendi.');
      } else {
        const result = await create.mutateAsync({
          data: {
            memberNo: values.memberNo,
            displayName: values.displayName,
            notificationChannel: values.notificationChannel,
            responsible: values.responsible,
          },
        });
        void message.success('Hane eklendi.');
        void navigate(`/haneler/${result.data.id}`);
      }
      await invalidateByPrefix(client, '/api/households');
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    }
  };

  return (
    <Form<Values>
      form={form}
      layout="vertical"
      onFinish={onFinish}
      requiredMark={false}
      preserve={false}
      initialValues={
        household ? { displayName: household.displayName } : { notificationChannel: 'App' }
      }
    >
      {error && <Alert type="error" showIcon message={error} style={{ marginBottom: 16 }} />}
      {!editing && (
        <Form.Item
          label="Üye no"
          name="memberNo"
          rules={[{ required: true, message: 'Üye no zorunludur.' }]}
        >
          <Input />
        </Form.Item>
      )}
      <Form.Item
        label="Hane adı"
        name="displayName"
        rules={[{ required: true, message: 'Hane adı zorunludur.' }]}
      >
        <Input />
      </Form.Item>
      {!editing && (
        <>
          <Form.Item label="Bildirim kanalı" name="notificationChannel">
            <Select
              options={[
                { value: 'App', label: 'Uygulama' },
                { value: 'Sms', label: 'SMS' },
              ]}
            />
          </Form.Item>
          <Form.Item
            label="Sorumlu adı soyadı"
            name={['responsible', 'fullName']}
            rules={[{ required: true, message: 'Sorumlu adı zorunludur.' }]}
          >
            <Input />
          </Form.Item>
          <Form.Item
            label="Sorumlu TC kimlik no"
            name={['responsible', 'nationalId']}
            rules={NATIONAL_ID_RULES}
          >
            <NationalIdInput />
          </Form.Item>
          <Form.Item label="Sorumlu telefon" name={['responsible', 'phone']} rules={PHONE_RULES}>
            <Input inputMode="tel" placeholder="05xx xxx xx xx" />
          </Form.Item>
        </>
      )}
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" htmlType="submit" loading={create.isPending || update.isPending}>
          Kaydet
        </Button>
      </Space>
    </Form>
  );
}
