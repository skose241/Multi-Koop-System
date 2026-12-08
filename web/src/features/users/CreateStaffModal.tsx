import { App, Alert, Button, Checkbox, Form, Input, Modal, Space } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import {
  useCreateStaffUser,
  useListRoles,
} from '../../api/generated/endpoints/kimlik-ve-yetki/kimlik-ve-yetki';
import { ApiError } from '../../api/errors';
import { applyFieldErrors } from '../../lib/formErrors';
import { describeError } from '../../lib/errorMessages';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { NATIONAL_ID_RULES, NationalIdInput } from '../auth/PinFields';
import { PHONE_RULES } from '../households/HouseholdFormModal';

interface Values {
  fullName: string;
  nationalId: string;
  phone: string;
  roleIds: string[];
}

/** Personel kullanıcısı açar. Mali roller burada atanamaz (yönetim kurulu ayrıca atar). */
export function CreateStaffModal({ open, onClose }: { open: boolean; onClose: () => void }) {
  return (
    <Modal
      open={open}
      title="Yeni personel kullanıcısı"
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      <CreateStaffForm onClose={onClose} />
    </Modal>
  );
}

function CreateStaffForm({ onClose }: { onClose: () => void }) {
  const [form] = Form.useForm<Values>();
  const client = useQueryClient();
  const { message } = App.useApp();
  const { data: roles } = useListRoles();
  const create = useCreateStaffUser();
  const [error, setError] = useState<string | null>(null);

  const onFinish = async (values: Values) => {
    setError(null);
    try {
      await create.mutateAsync({ data: { ...values, roleIds: values.roleIds ?? [] } });
      void message.success('Kullanıcı eklendi. İlk girişini SMS kodu (OTP) ile yapacak.');
      await invalidateByPrefix(client, '/api/users');
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    }
  };

  const assignable = (roles?.data ?? []).filter((r) => !r.isFinancial);

  return (
    <>
      <Alert
        type="info"
        showIcon
        style={{ marginBottom: 16 }}
        message="Mali roller (kasiyer, muhasebe, yönetim kurulu, veteriner) burada verilemez; kullanıcı rolsüz açılır ve mali rolü yönetim kurulu atar."
      />
      {error && <Alert type="error" showIcon message={error} style={{ marginBottom: 16 }} />}
      <Form<Values>
        form={form}
        layout="vertical"
        onFinish={onFinish}
        requiredMark={false}
        preserve={false}
      >
        <Form.Item
          label="Adı soyadı"
          name="fullName"
          rules={[{ required: true, message: 'Ad soyad zorunludur.' }]}
        >
          <Input />
        </Form.Item>
        <Form.Item label="TC kimlik no" name="nationalId" rules={NATIONAL_ID_RULES}>
          <NationalIdInput />
        </Form.Item>
        <Form.Item label="Telefon" name="phone" rules={PHONE_RULES}>
          <Input inputMode="tel" placeholder="05xx xxx xx xx" />
        </Form.Item>
        <Form.Item label="Roller (isteğe bağlı)" name="roleIds">
          <Checkbox.Group
            options={assignable.map((r) => ({ value: r.id, label: r.name }))}
            style={{ display: 'flex', flexDirection: 'column', gap: 4 }}
          />
        </Form.Item>
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" htmlType="submit" loading={create.isPending}>
            Ekle
          </Button>
        </Space>
      </Form>
    </>
  );
}
