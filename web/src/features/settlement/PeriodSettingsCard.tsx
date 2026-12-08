import { Alert, App, Button, Card, Descriptions, Form, InputNumber, Modal, Space } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { ApiError } from '../../api/errors';
import {
  useGetPeriodSettings,
  useSetPeriodStartDay,
} from '../../api/generated/endpoints/hakedis/hakedis';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { describeError } from '../../lib/errorMessages';
import { formatDate, toNumber } from '../../lib/format';
import { applyFieldErrors } from '../../lib/formErrors';
import { periodLabel } from '../../lib/period';
import { invalidateByPrefix } from '../../lib/queryHelpers';

export function PeriodSettingsCard() {
  const { hasPermission } = useAuth();
  const canManage = hasPermission(P.SettlementPeriodSettingsManage);
  const { data, isPending, error } = useGetPeriodSettings();
  const [open, setOpen] = useState(false);
  const settings = data?.data;

  return (
    <Card
      title="Dönem ayarı"
      loading={isPending}
      extra={canManage && <Button onClick={() => setOpen(true)}>Başlangıç gününü değiştir</Button>}
    >
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      {settings && (
        <Descriptions column={{ xs: 1, md: 2 }} size="small" bordered>
          <Descriptions.Item label="Dönem başlangıç günü">
            Her ayın {toNumber(settings.startDay)}. günü{settings.isDefault ? ' (varsayılan)' : ''}
          </Descriptions.Item>
          <Descriptions.Item label="Şimdiki dönem">
            {settings.currentPeriod ? periodLabel(settings.currentPeriod) : '-'}
          </Descriptions.Item>
          <Descriptions.Item label="Sonraki dönem (önizleme)">
            {formatDate(settings.nextPeriodStart)} - {formatDate(settings.nextPeriodEnd)}
          </Descriptions.Item>
          <Descriptions.Item label="Son güncelleme">
            {settings.updatedAt ? formatDate(settings.updatedAt) : '-'}
          </Descriptions.Item>
        </Descriptions>
      )}
      <Modal
        open={open}
        title="Dönem başlangıç günü"
        footer={null}
        onCancel={() => setOpen(false)}
        destroyOnHidden
      >
        {settings && (
          <StartDayForm startDay={toNumber(settings.startDay)} onClose={() => setOpen(false)} />
        )}
      </Modal>
    </Card>
  );
}

function StartDayForm({ startDay, onClose }: { startDay: number; onClose: () => void }) {
  const [form] = Form.useForm<{ startDay: number }>();
  const watched = Form.useWatch('startDay', form);
  const debounced = useDebounced(watched, 400);
  const valid = Number.isInteger(debounced) && debounced >= 1 && debounced <= 28;
  const previewQuery = useGetPeriodSettings(
    { previewStartDay: debounced },
    { query: { enabled: valid && debounced !== startDay } },
  );
  const client = useQueryClient();
  const { message } = App.useApp();
  const save = useSetPeriodStartDay();
  const [error, setError] = useState<string | null>(null);

  const onFinish = async (values: { startDay: number }) => {
    setError(null);
    try {
      const result = await save.mutateAsync({ data: { startDay: values.startDay } });
      void message.success(
        `Başlangıç günü güncellendi. Sonraki dönem: ${formatDate(result.data.nextPeriodStart)} - ${formatDate(result.data.nextPeriodEnd)}.`,
      );
      await invalidateByPrefix(client, '/api/settlement');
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
        title="Değişiklik yalnızca henüz oluşmamış dönemleri etkiler; açık ve kapalı dönemlerin tarihleri değişmez (geçiş dönemi kısa ya da uzun olabilir). Süt firmasının ödeme dönemine göre belirleyin."
      />
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form form={form} layout="vertical" initialValues={{ startDay }} onFinish={onFinish}>
        <Form.Item
          label="Başlangıç günü (1-28)"
          name="startDay"
          rules={[
            {
              required: true,
              type: 'number',
              min: 1,
              max: 28,
              message: '1 ile 28 arasında bir gün girin.',
            },
          ]}
        >
          <InputNumber min={1} max={28} precision={0} aria-label="Başlangıç günü" />
        </Form.Item>
        {valid && debounced !== startDay && previewQuery.data && (
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            title={`Yeni ayarla sonraki dönem: ${formatDate(previewQuery.data.data.nextPeriodStart)} - ${formatDate(previewQuery.data.data.nextPeriodEnd)}`}
          />
        )}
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

function useDebounced<T>(value: T, ms: number): T {
  const [v, setV] = useState(value);
  useEffect(() => {
    const t = setTimeout(() => setV(value), ms);
    return () => clearTimeout(t);
  }, [value, ms]);
  return v;
}
