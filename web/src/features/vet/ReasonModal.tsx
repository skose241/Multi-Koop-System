import { Alert, Button, Form, Input, Modal, Space } from 'antd';
import { useState, type ReactNode } from 'react';
import { ApiError } from '../../api/errors';
import { describeError } from '../../lib/errorMessages';
import { applyFieldErrors } from '../../lib/formErrors';
import { useSingleFlight } from './useSingleFlight';

/** Gerekçe isteyen işlem penceresi (iptal, düzeltme onayı vb.). Gerekçe 3-300 karakter. */
export function ReasonModal({
  open,
  title,
  info,
  okText,
  danger,
  reasonLabel = 'Gerekçe',
  optional = false,
  onSubmit,
  onClose,
}: {
  open: boolean;
  title: string;
  info?: ReactNode;
  okText: string;
  danger?: boolean;
  reasonLabel?: string;
  /** true ise gerekçe isteğe bağlıdır (boşsa '' gönderilir). */
  optional?: boolean;
  onSubmit: (reason: string) => Promise<void>;
  onClose: () => void;
}) {
  return (
    <Modal open={open} title={title} footer={null} onCancel={onClose} destroyOnHidden>
      <ReasonForm
        info={info}
        okText={okText}
        danger={danger}
        reasonLabel={reasonLabel}
        optional={optional}
        onSubmit={onSubmit}
        onClose={onClose}
      />
    </Modal>
  );
}

function ReasonForm({
  info,
  okText,
  danger,
  reasonLabel,
  optional,
  onSubmit,
  onClose,
}: {
  info?: ReactNode;
  okText: string;
  danger?: boolean;
  reasonLabel: string;
  optional: boolean;
  onSubmit: (reason: string) => Promise<void>;
  onClose: () => void;
}) {
  const [form] = Form.useForm<{ reason: string }>();
  const [pending, setPending] = useState(false);
  const guard = useSingleFlight();
  const [error, setError] = useState<string | null>(null);

  const finish = async (v: { reason: string }) => {
    setError(null);
    setPending(true);
    try {
      await onSubmit((v.reason ?? '').trim());
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    } finally {
      setPending(false);
    }
  };

  return (
    <>
      {info && <div style={{ marginBottom: 16 }}>{info}</div>}
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form
        form={form}
        layout="vertical"
        requiredMark={false}
        onFinish={(v) => void guard(() => finish(v))}
      >
        <Form.Item
          label={optional ? `${reasonLabel} (isteğe bağlı)` : reasonLabel}
          name="reason"
          rules={[
            { required: !optional, whitespace: !optional, message: 'Gerekçe zorunludur.' },
            { min: optional ? 0 : 3, message: 'Gerekçe en az 3 karakter olmalı.' },
            { max: 300, message: 'Gerekçe en fazla 300 karakter olabilir.' },
          ]}
        >
          <Input.TextArea rows={3} maxLength={300} showCount />
        </Form.Item>
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" danger={danger} htmlType="submit" loading={pending}>
            {okText}
          </Button>
        </Space>
      </Form>
    </>
  );
}
