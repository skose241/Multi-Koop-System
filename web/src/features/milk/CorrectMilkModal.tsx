import { Alert, App, Button, Form, Input, Modal, Space, Typography } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { ApiError } from '../../api/errors';
import { useCorrectMilkRecord } from '../../api/generated/endpoints/süt-takip/süt-takip';
import type { MilkRecordDto } from '../../api/generated/model';
import { KgInput, kgRule } from '../../components/KgInput';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatQuantity } from '../../lib/format';
import { applyFieldErrors } from '../../lib/formErrors';
import { parseKg } from '../../lib/kgInput';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { sessionLabel } from './labels';

interface Values {
  newKg: string;
  reason: string;
}

/** Düzeltme onay penceresi: yeni miktar + zorunlu gerekçe. Eski değer geçmişte korunur. */
export function CorrectMilkModal({
  record,
  open,
  onClose,
}: {
  record: MilkRecordDto;
  open: boolean;
  onClose: () => void;
}) {
  return (
    <Modal open={open} title="Süt kaydını düzelt" footer={null} onCancel={onClose} destroyOnHidden>
      <CorrectForm record={record} onClose={onClose} />
    </Modal>
  );
}

function CorrectForm({ record, onClose }: { record: MilkRecordDto; onClose: () => void }) {
  const [form] = Form.useForm<Values>();
  const client = useQueryClient();
  const { message } = App.useApp();
  const correct = useCorrectMilkRecord();
  const [error, setError] = useState<string | null>(null);

  const onFinish = async (values: Values) => {
    setError(null);
    const parsed = parseKg(values.newKg);
    if (!parsed.ok) return;
    try {
      await correct.mutateAsync({
        id: record.id,
        data: { newKg: parsed.value, reason: values.reason.trim() },
      });
      void message.success('Süt kaydı düzeltildi.');
      await Promise.all([
        invalidateByPrefix(client, '/api/milk'),
        invalidateByPrefix(client, '/api/ledger'),
        invalidateByPrefix(client, '/api/settlement'),
      ]);
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    }
  };

  return (
    <Form form={form} layout="vertical" onFinish={(v) => void onFinish(v)}>
      <Typography.Paragraph>
        {record.householdName} · {formatDate(record.collectionDate)} {sessionLabel(record.session)}{' '}
        · şimdiki değer: <strong>{formatQuantity(record.kg)} kg</strong>
      </Typography.Paragraph>
      <Alert
        type="warning"
        showIcon
        style={{ marginBottom: 16 }}
        title="Okunan değer silinmez; düzeltme geçmişe eski ve yeni değer, gerekçe ve düzelten kişiyle yazılır. Hanenin süt alacağı yeni değere göre güncellenir."
      />
      <Form.Item name="newKg" label="Yeni miktar" rules={[kgRule]}>
        <KgInput aria-label="Yeni miktar (kg)" />
      </Form.Item>
      <Form.Item
        name="reason"
        label="Gerekçe"
        rules={[
          { required: true, whitespace: true, message: 'Gerekçe zorunludur.' },
          { min: 3, message: 'Gerekçe en az 3 karakter olmalı.' },
          { max: 300, message: 'Gerekçe en çok 300 karakter olabilir.' },
        ]}
      >
        <Input.TextArea rows={3} maxLength={300} showCount aria-label="Gerekçe" />
      </Form.Item>
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form.Item style={{ marginBottom: 0, textAlign: 'right' }}>
        <ModalButtons onCancel={onClose} loading={correct.isPending} />
      </Form.Item>
    </Form>
  );
}

function ModalButtons({ onCancel, loading }: { onCancel: () => void; loading: boolean }) {
  return (
    <Space>
      <Button onClick={onCancel}>Vazgeç</Button>
      <Button type="primary" htmlType="submit" loading={loading}>
        Düzeltmeyi kaydet
      </Button>
    </Space>
  );
}
