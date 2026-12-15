import { useQueryClient } from '@tanstack/react-query';
import { Alert, App, Button, Card, Descriptions, Form, InputNumber, Modal, Space } from 'antd';
import { useState } from 'react';
import { ApiError } from '../../api/errors';
import {
  useGetAdvanceSettings,
  useSetAdvanceExpiryDays,
} from '../../api/generated/endpoints/avans/avans';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { describeError } from '../../lib/errorMessages';
import { formatDate, toNumber } from '../../lib/format';
import { applyFieldErrors } from '../../lib/formErrors';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { useSingleFlight } from '../vet/useSingleFlight';

/** Sunucudaki `AdvanceRules.MinExpiryDays/MaxExpiryDays` ile aynı (son söz sunucuda). */
export const EXPIRY_MIN = 1;
export const EXPIRY_MAX = 60;

/** Onaylı avansın ödeme süresi ayarı (gün). Görmek için avans izinleri, değiştirmek için Settlement.PeriodSettings.Manage. */
export function AdvanceSettingsCard() {
  const { hasPermission } = useAuth();
  const canManage = hasPermission(P.SettlementPeriodSettingsManage);
  const { data, isPending, error } = useGetAdvanceSettings();
  const [open, setOpen] = useState(false);
  const settings = data?.data;

  return (
    <Card
      title="Avans ayarı"
      loading={isPending}
      extra={canManage && <Button onClick={() => setOpen(true)}>Süreyi değiştir</Button>}
    >
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      {settings && (
        <Descriptions column={{ xs: 1, md: 2 }} size="small" bordered>
          <Descriptions.Item label="Onaylı avans ödeme süresi">
            {toNumber(settings.expiryDays)} gün{settings.isDefault ? ' (varsayılan)' : ''}
          </Descriptions.Item>
          <Descriptions.Item label="Son güncelleme">
            {settings.updatedAt ? formatDate(settings.updatedAt) : '-'}
          </Descriptions.Item>
        </Descriptions>
      )}
      <Modal
        open={open}
        title="Avans ödeme süresi"
        footer={null}
        onCancel={() => setOpen(false)}
        destroyOnHidden
      >
        {settings && (
          <ExpiryForm days={toNumber(settings.expiryDays)} onClose={() => setOpen(false)} />
        )}
      </Modal>
    </Card>
  );
}

function ExpiryForm({ days, onClose }: { days: number; onClose: () => void }) {
  const [form] = Form.useForm<{ expiryDays: number }>();
  const client = useQueryClient();
  const { message } = App.useApp();
  const save = useSetAdvanceExpiryDays();
  const guard = useSingleFlight();
  const [error, setError] = useState<string | null>(null);

  const onFinish = async (values: { expiryDays: number }) => {
    setError(null);
    try {
      await save.mutateAsync({ data: { expiryDays: values.expiryDays } });
      void message.success('Avans ödeme süresi güncellendi.');
      await invalidateByPrefix(client, '/api/advance');
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    }
  };

  return (
    <>
      <Alert
        type="info"
        showIcon
        style={{ marginBottom: 16 }}
        title="Yeni süre yalnızca bundan sonra onaylanan avanslara uygulanır; onaylı avansların son ödeme günü onay anında sabitlenmiştir. Süre, onay gününden başlayıp N. günün sonunda (23:59) dolar."
      />
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form
        form={form}
        layout="vertical"
        initialValues={{ expiryDays: days }}
        onFinish={(v) => void guard(() => onFinish(v))}
      >
        <Form.Item
          label={`Süre (gün, ${EXPIRY_MIN}-${EXPIRY_MAX})`}
          name="expiryDays"
          rules={[
            {
              required: true,
              type: 'number',
              min: EXPIRY_MIN,
              max: EXPIRY_MAX,
              message: `${EXPIRY_MIN} ile ${EXPIRY_MAX} arasında bir gün girin.`,
            },
          ]}
        >
          <InputNumber min={EXPIRY_MIN} max={EXPIRY_MAX} precision={0} aria-label="Süre (gün)" />
        </Form.Item>
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" htmlType="submit" loading={save.isPending}>
            Kaydet
          </Button>
        </Space>
      </Form>
    </>
  );
}
