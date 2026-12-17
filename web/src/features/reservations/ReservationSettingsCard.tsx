import { Alert, App, Button, Card, Form, InputNumber, Select, Space } from 'antd';
import { useState } from 'react';
import { ApiError } from '../../api/errors';
import {
  useGetReservationSettings,
  useSetReservationSettings,
} from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import type { ReservationSettingsDto } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { applyFieldErrors } from '../../lib/formErrors';
import { toNumber } from '../../lib/format';
import { useSingleFlight } from '../vet/useSingleFlight';
import { useRefreshReservations } from './access';
import { fieldToGapHours, gapToField, type GapUnit } from './time';

interface Values {
  waterMaxHours: number;
  gapValue: number;
  gapUnit: GapUnit;
  horizonDays: number;
  farmerCancelHoursBefore: number;
  machineMaxOpenRequests: number;
}

/**
 * Su üst sınırı (saat), su ara süresi (gün olarak gösterilir, saat olarak gönderilir; 24'ün katı olmayan değer saat
 * biriminde gösterilir ve bozulmaz), kaç gün ilerisi, çiftçi iptal süresi, makinede açık talep sayısı.
 */
export function ReservationSettingsCard() {
  const settings = useGetReservationSettings();
  return (
    <Card title="Rezervasyon ayarları" loading={settings.isPending}>
      {settings.error && <Alert type="error" showIcon title={describeError(settings.error)} />}
      {settings.data && <SettingsForm settings={settings.data.data} />}
    </Card>
  );
}

function SettingsForm({ settings }: { settings: ReservationSettingsDto }) {
  const { message } = App.useApp();
  const refresh = useRefreshReservations();
  const save = useSetReservationSettings();
  const guard = useSingleFlight();
  const [form] = Form.useForm<Values>();
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const gap = gapToField(toNumber(settings.waterMinGapHours));

  const initial: Values = {
    waterMaxHours: toNumber(settings.waterMaxHours),
    gapValue: gap.value,
    gapUnit: gap.unit,
    horizonDays: toNumber(settings.horizonDays),
    farmerCancelHoursBefore: toNumber(settings.farmerCancelHoursBefore),
    machineMaxOpenRequests: toNumber(settings.machineMaxOpenRequests),
  };

  const finish = async (v: Values) => {
    setError(null);
    setPending(true);
    try {
      await save.mutateAsync({
        data: {
          waterMaxHours: v.waterMaxHours,
          waterMinGapHours: fieldToGapHours(v.gapValue, v.gapUnit),
          horizonDays: v.horizonDays,
          farmerCancelHoursBefore: v.farmerCancelHoursBefore,
          machineMaxOpenRequests: v.machineMaxOpenRequests,
        },
      });
      void message.success('Ayarlar kaydedildi.');
      await refresh();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    } finally {
      setPending(false);
    }
  };

  return (
    <Form<Values>
      form={form}
      layout="vertical"
      requiredMark={false}
      initialValues={initial}
      onFinish={(v) => void guard(() => finish(v))}
      style={{ maxWidth: 520 }}
    >
      <Form.Item
        label="Su: tek seferlik üst sınır (saat)"
        name="waterMaxHours"
        extra="Bir rezervasyonda aralıksız en çok kaç saat su kullanılabilir."
        rules={[{ required: true, message: 'Değer girin.' }]}
      >
        <InputNumber
          min={0.5}
          max={24}
          step={0.5}
          precision={1}
          aria-label="Su üst sınırı (saat)"
        />
      </Form.Item>
      <Form.Item
        label="Su: aynı hane ve aynı kuyuda iki rezervasyon arası en az süre"
        extra="Gün olarak girilir. 24 saatin katı olmayan bir değer varsa saat birimiyle gösterilir; değer bozulmaz."
        required
      >
        <Space.Compact>
          <Form.Item name="gapValue" noStyle rules={[{ required: true, message: 'Değer girin.' }]}>
            <InputNumber min={0} precision={0} aria-label="Ara süresi değeri" />
          </Form.Item>
          <Form.Item name="gapUnit" noStyle>
            <Select
              aria-label="Ara süresi birimi"
              style={{ width: 90 }}
              options={[
                { value: 'day', label: 'gün' },
                { value: 'hour', label: 'saat' },
              ]}
            />
          </Form.Item>
        </Space.Compact>
      </Form.Item>
      <Form.Item
        label="Kaç gün ilerisine rezervasyon alınır"
        name="horizonDays"
        rules={[{ required: true, message: 'Değer girin.' }]}
      >
        <InputNumber min={1} precision={0} aria-label="İleri tarih penceresi (gün)" />
      </Form.Item>
      <Form.Item
        label="Çiftçi iptal süresi (saat)"
        name="farmerCancelHoursBefore"
        extra="Onaylı rezervasyonu çiftçi, başlangıca bu kadar saatten fazla varken gerekçesiz iptal edebilir."
        rules={[{ required: true, message: 'Değer girin.' }]}
      >
        <InputNumber min={0} precision={0} aria-label="Çiftçi iptal süresi (saat)" />
      </Form.Item>
      <Form.Item
        label="Makinede bir hanenin açık talep sayısı"
        name="machineMaxOpenRequests"
        extra="Bir hane aynı makinede en çok bu kadar açık (bekleyen ya da onaylı) işe sahip olabilir."
        rules={[{ required: true, message: 'Değer girin.' }]}
      >
        <InputNumber min={1} precision={0} aria-label="Makinede açık talep sayısı" />
      </Form.Item>
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Button type="primary" htmlType="submit" loading={pending}>
        Ayarları kaydet
      </Button>
    </Form>
  );
}
