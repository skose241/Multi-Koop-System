import { Alert, App, Button, Form, Input, Modal, Space, Typography } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { ApiError } from '../../api/errors';
import { useReverseLedgerEntry } from '../../api/generated/endpoints/cari-hesap/cari-hesap';
import type { LedgerEntryDto } from '../../api/generated/model';
import { SignedMoney } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDate } from '../../lib/format';
import { applyFieldErrors } from '../../lib/formErrors';
import { invalidateByPrefix } from '../../lib/queryHelpers';

interface Values {
  reason: string;
}

export function ReverseEntryModal({
  entry,
  onClose,
}: {
  entry: LedgerEntryDto | null;
  onClose: () => void;
}) {
  return (
    <Modal
      open={entry !== null}
      title="Kaydı ters çevir"
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      {entry && <ReverseForm entry={entry} onClose={onClose} />}
    </Modal>
  );
}

function ReverseForm({ entry, onClose }: { entry: LedgerEntryDto; onClose: () => void }) {
  const [form] = Form.useForm<Values>();
  const client = useQueryClient();
  const { message } = App.useApp();
  const reverse = useReverseLedgerEntry();
  const [error, setError] = useState<string | null>(null);

  const onFinish = async (values: Values) => {
    setError(null);
    try {
      await reverse.mutateAsync({ id: entry.id, data: { reason: values.reason.trim() } });
      void message.success('Ters kayıt eklendi.');
      await Promise.all([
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
    <>
      <Alert
        type="warning"
        showIcon
        style={{ marginBottom: 16 }}
        title="Kayıt silinmez ve değişmez; yönü tersine yeni bir düzeltme kaydı eklenir. Ters kayıt şimdiki açık döneme yazılır, orijinal kayıt kilitli dönemde olsa bile. Bir kayıt yalnızca bir kez ters çevrilebilir."
      />
      <Typography.Paragraph>
        {formatDate(entry.occurredAt)} · {entry.categoryLabel} ·{' '}
        <SignedMoney value={entry.signedAmount} strong />
      </Typography.Paragraph>
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form<Values> form={form} layout="vertical" onFinish={onFinish} requiredMark={false}>
        <Form.Item
          label="Gerekçe"
          name="reason"
          rules={[
            { required: true, whitespace: true, message: 'Gerekçe zorunludur.' },
            { min: 3, message: 'Gerekçe en az 3 karakter olmalı.' },
            { max: 300, message: 'Gerekçe en fazla 300 karakter olabilir.' },
          ]}
          extra="Gerekçe yalnızca personele görünür; çiftçi dökümünde kayıt “Düzeltme kaydı” olarak görünür."
        >
          <Input.TextArea rows={3} maxLength={300} showCount />
        </Form.Item>
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" danger htmlType="submit" loading={reverse.isPending}>
            Ters çevir
          </Button>
        </Space>
      </Form>
    </>
  );
}
