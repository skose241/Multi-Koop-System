import { App, Alert, Button, Form, Input, Modal, Space } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useChangeResponsible } from '../../api/generated/endpoints/haneler/haneler';
import { ApiError } from '../../api/errors';
import { applyFieldErrors } from '../../lib/formErrors';
import { describeError } from '../../lib/errorMessages';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { NATIONAL_ID_RULES, NationalIdInput } from '../auth/PinFields';
import { PHONE_RULES } from './HouseholdFormModal';

interface Values {
  fullName: string;
  nationalId: string;
  phone: string;
}

export function ChangeResponsibleModal({
  open,
  onClose,
  householdId,
}: {
  open: boolean;
  onClose: () => void;
  householdId: string;
}) {
  return (
    <Modal open={open} title="Sorumluyu değiştir" footer={null} onCancel={onClose} destroyOnHidden>
      <ChangeResponsibleForm onClose={onClose} householdId={householdId} />
    </Modal>
  );
}

function ChangeResponsibleForm({
  onClose,
  householdId,
}: {
  onClose: () => void;
  householdId: string;
}) {
  const [form] = Form.useForm<Values>();
  const client = useQueryClient();
  const { message } = App.useApp();
  const change = useChangeResponsible();
  const [error, setError] = useState<string | null>(null);

  const onFinish = async (values: Values) => {
    setError(null);
    try {
      const result = await change.mutateAsync({
        id: householdId,
        data: { newResponsible: values },
      });
      void message.success(
        result.data.existingNameKept
          ? 'Sorumlu değiştirildi. Bu kişi sistemde zaten kayıtlıydı; mevcut adı korundu.'
          : 'Sorumlu değiştirildi.',
      );
      await invalidateByPrefix(client, '/api/households');
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e, /^newResponsible\./);
      setError(describeError(e));
    }
  };

  return (
    <>
      <Alert
        type="warning"
        showIcon
        style={{ marginBottom: 16 }}
        message="Hanenin geçmişi ve bakiyesi korunur. Eski sorumlunun PIN'i ve oturumları geçersiz olur; yeni sorumlu ilk girişini SMS kodu (OTP) ile yapar."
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
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" htmlType="submit" loading={change.isPending}>
            Sorumluyu değiştir
          </Button>
        </Space>
      </Form>
    </>
  );
}
