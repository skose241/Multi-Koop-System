import { useQueryClient } from '@tanstack/react-query';
import { Alert, App, Button, Checkbox, Form, Input, Modal, Space } from 'antd';
import { useState } from 'react';
import { ApiError } from '../../api/errors';
import {
  useCreateVetCustomer,
  useUpdateVetCustomer,
} from '../../api/generated/endpoints/veteriner/veteriner';
import type { VetCustomerDto } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { applyFieldErrors } from '../../lib/formErrors';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { useSingleFlight } from './useSingleFlight';

interface Values {
  name: string;
  phone: string;
  village?: string;
  note?: string;
  isActive: boolean;
}

/**
 * Üye dışı müşteri oluşturma/düzenleme. Düzenlemede `customer` ayrıntıdan gelir (telefon açık);
 * listedeki maskeli telefonla düzenleme açılmaz.
 */
export function CustomerFormModal({
  open,
  customer,
  onClose,
  onSaved,
}: {
  open: boolean;
  customer: VetCustomerDto | null;
  onClose: () => void;
  onSaved?: (c: VetCustomerDto) => void;
}) {
  return (
    <Modal
      open={open}
      title={customer ? 'Müşteriyi düzenle' : 'Yeni üye dışı müşteri'}
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      <CustomerForm customer={customer} onClose={onClose} onSaved={onSaved} />
    </Modal>
  );
}

function CustomerForm({
  customer,
  onClose,
  onSaved,
}: {
  customer: VetCustomerDto | null;
  onClose: () => void;
  onSaved?: (c: VetCustomerDto) => void;
}) {
  const [form] = Form.useForm<Values>();
  const client = useQueryClient();
  const guard = useSingleFlight();
  const { message } = App.useApp();
  const create = useCreateVetCustomer();
  const update = useUpdateVetCustomer();
  const [error, setError] = useState<string | null>(null);
  const pending = create.isPending || update.isPending;

  const finish = async (v: Values) => {
    if (pending) return;
    setError(null);
    const body = {
      name: v.name.trim(),
      phone: v.phone.trim(),
      village: v.village?.trim() || null,
      note: v.note?.trim() || null,
    };
    try {
      const res = customer
        ? await update.mutateAsync({ id: customer.id, data: { ...body, isActive: v.isActive } })
        : await create.mutateAsync({ data: body });
      await invalidateByPrefix(client, '/api/vet/customers');
      await invalidateByPrefix(client, '/api/vet/balances');
      void message.success(customer ? 'Müşteri güncellendi.' : 'Müşteri eklendi.');
      onSaved?.(res.data);
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    }
  };

  return (
    <>
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form<Values>
        form={form}
        layout="vertical"
        requiredMark={false}
        onFinish={(v) => void guard(() => finish(v))}
        initialValues={{
          name: customer?.name ?? '',
          phone: customer?.phone ?? '',
          village: customer?.village ?? '',
          note: customer?.note ?? '',
          isActive: customer?.isActive ?? true,
        }}
      >
        <Form.Item
          label="Ad soyad"
          name="name"
          rules={[{ required: true, whitespace: true, message: 'Ad soyad zorunludur.' }]}
        >
          <Input maxLength={100} />
        </Form.Item>
        <Form.Item
          label="Telefon"
          name="phone"
          extra="Cep telefonu (5XXXXXXXXX). Müşterinin sisteme girişi yoktur."
          rules={[{ required: true, whitespace: true, message: 'Telefon zorunludur.' }]}
        >
          <Input inputMode="tel" maxLength={20} />
        </Form.Item>
        <Form.Item label="Köy" name="village">
          <Input maxLength={100} />
        </Form.Item>
        <Form.Item label="Not" name="note" extra="Yalnızca siz görürsünüz.">
          <Input.TextArea rows={2} maxLength={300} />
        </Form.Item>
        {customer && (
          <Form.Item name="isActive" valuePropName="checked">
            <Checkbox>Aktif (pasif müşteriye yeni işlem girilemez)</Checkbox>
          </Form.Item>
        )}
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" htmlType="submit" loading={pending}>
            Kaydet
          </Button>
        </Space>
      </Form>
    </>
  );
}
