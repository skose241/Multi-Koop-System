import { Alert, App, Button, DatePicker, Form, Input, Modal, Select, Space } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import type { Dayjs } from 'dayjs';
import { useState } from 'react';
import { ApiError } from '../../api/errors';
import {
  useCreatePriceItem,
  useSetPrice,
  useVoidPriceVersion,
} from '../../api/generated/endpoints/fiyatlar/fiyatlar';
import type { LedgerUnit, PriceItemDto } from '../../api/generated/model';
import { MoneyInput, moneyRule } from '../../components/MoneyInput';
import { parseMoney, type MoneyLimits } from '../../lib/moneyInput';
import { isTodayOrBeforeInTurkey } from '../../lib/turkeyTime';
import { describeError } from '../../lib/errorMessages';
import { formatDate } from '../../lib/format';
import { applyFieldErrors } from '../../lib/formErrors';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { MODULE_LABEL, UNIT_LABEL, unitLabel } from '../ledger/labels';
import type { PriceVersionRow } from './priceChartData';

const unitOptions = Object.entries(UNIT_LABEL).map(([value, label]) => ({ value, label }));
// Fiyat kalemi modülleri (sunucudaki izinli kaynaklarla aynı).
const moduleOptions = Object.entries(MODULE_LABEL).map(([value, label]) => ({ value, label }));

function useSubmit() {
  const [error, setError] = useState<string | null>(null);
  return { error, setError };
}

// ---- Yeni kalem ----
interface ItemValues {
  code: string;
  name: string;
  unit: LedgerUnit;
  module: string;
}

export function CreateItemModal({ open, onClose }: { open: boolean; onClose: () => void }) {
  return (
    <Modal open={open} title="Yeni fiyat kalemi" footer={null} onCancel={onClose} destroyOnHidden>
      <CreateItemForm onClose={onClose} />
    </Modal>
  );
}

function CreateItemForm({ onClose }: { onClose: () => void }) {
  const [form] = Form.useForm<ItemValues>();
  const client = useQueryClient();
  const { message } = App.useApp();
  const create = useCreatePriceItem();
  const { error, setError } = useSubmit();

  const onFinish = async (values: ItemValues) => {
    setError(null);
    try {
      await create.mutateAsync({ data: { ...values, name: values.name.trim() } });
      void message.success('Fiyat kalemi eklendi.');
      await invalidateByPrefix(client, '/api/prices');
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    }
  };

  return (
    <>
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form<ItemValues> form={form} layout="vertical" onFinish={onFinish} requiredMark={false}>
        <Form.Item
          label="Kod"
          name="code"
          extra="Küçük harf, rakam ve tire (örn. yem-cuval)."
          rules={[
            { required: true, message: 'Kod zorunludur.' },
            { pattern: /^[a-z][a-z0-9-]*$/, message: 'Kod küçük harf, rakam ve tire içermeli.' },
          ]}
        >
          <Input maxLength={50} />
        </Form.Item>
        <Form.Item
          label="Ad"
          name="name"
          rules={[{ required: true, whitespace: true, message: 'Ad zorunludur.' }]}
        >
          <Input maxLength={100} />
        </Form.Item>
        <Form.Item label="Birim" name="unit" rules={[{ required: true, message: 'Birim seçin.' }]}>
          <Select options={unitOptions} />
        </Form.Item>
        <Form.Item
          label="Modül"
          name="module"
          rules={[{ required: true, message: 'Modül seçin.' }]}
        >
          <Select options={moduleOptions} />
        </Form.Item>
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" htmlType="submit" loading={create.isPending}>
            Kaydet
          </Button>
        </Space>
      </Form>
    </>
  );
}

// ---- Yeni fiyat ----
const PRICE_LIMITS: MoneyLimits = { maxDecimals: 4, min: 0, max: 999_999.9999 };

interface PriceValues {
  price: string;
  validFrom: Dayjs;
  note?: string;
}

/** Bugün ve öncesi seçilemez: yeni fiyat en erken yarın geçerli olur. */
export const disableUntilToday = (current: Dayjs) => isTodayOrBeforeInTurkey(current);

export function SetPriceModal({
  item,
  onClose,
}: {
  item: PriceItemDto | null;
  onClose: () => void;
}) {
  return (
    <Modal
      open={item !== null}
      title={item ? `Yeni fiyat: ${item.name}` : ''}
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      {item && <SetPriceForm item={item} onClose={onClose} />}
    </Modal>
  );
}

function SetPriceForm({ item, onClose }: { item: PriceItemDto; onClose: () => void }) {
  const [form] = Form.useForm<PriceValues>();
  const client = useQueryClient();
  const { message } = App.useApp();
  const setPrice = useSetPrice();
  const { error, setError } = useSubmit();

  const onFinish = async (values: PriceValues) => {
    setError(null);
    const price = parseMoney(values.price, PRICE_LIMITS);
    if (!price.ok) return;
    try {
      await setPrice.mutateAsync({
        id: item.id,
        data: {
          price: price.value,
          validFrom: values.validFrom.format('YYYY-MM-DD'),
          note: values.note?.trim() ? values.note.trim() : null,
        },
      });
      void message.success('Yeni fiyat kaydedildi; herkese bildirim gönderildi.');
      await invalidateByPrefix(client, '/api/prices');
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
        title="Yeni fiyat en erken yarın için girilebilir. Girilen fiyat değiştirilemez; yürürlüğe girmeden önce iptal edilebilir. Kaydedilince tüm kullanıcılara bildirim gider."
      />
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form<PriceValues> form={form} layout="vertical" onFinish={onFinish} requiredMark={false}>
        <Form.Item
          label={`Fiyat (TL/${unitLabel(item.unit)})`}
          name="price"
          extra="En fazla 4 ondalık basamak."
          rules={[moneyRule(PRICE_LIMITS)]}
        >
          <MoneyInput limits={PRICE_LIMITS} aria-label="Fiyat" />
        </Form.Item>
        <Form.Item
          label="Geçerlilik başlangıcı"
          name="validFrom"
          rules={[{ required: true, message: 'Tarih seçin.' }]}
        >
          <DatePicker
            format="DD.MM.YYYY"
            disabledDate={disableUntilToday}
            placeholder="GG.AA.YYYY"
            aria-label="Geçerlilik başlangıcı"
          />
        </Form.Item>
        <Form.Item label="Not" name="note">
          <Input maxLength={300} />
        </Form.Item>
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" htmlType="submit" loading={setPrice.isPending}>
            Kaydet
          </Button>
        </Space>
      </Form>
    </>
  );
}

// ---- Sürüm iptali ----
export function VoidVersionModal({
  version,
  onClose,
}: {
  version: PriceVersionRow | null;
  onClose: () => void;
}) {
  return (
    <Modal
      open={version !== null}
      title="Fiyat değişikliğini iptal et"
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      {version && <VoidVersionForm version={version} onClose={onClose} />}
    </Modal>
  );
}

function VoidVersionForm({ version, onClose }: { version: PriceVersionRow; onClose: () => void }) {
  const [form] = Form.useForm<{ reason: string }>();
  const client = useQueryClient();
  const { message } = App.useApp();
  const voidVersion = useVoidPriceVersion();
  const { error, setError } = useSubmit();

  const onFinish = async (values: { reason: string }) => {
    setError(null);
    try {
      await voidVersion.mutateAsync({ id: version.id, data: { reason: values.reason.trim() } });
      void message.success('Fiyat değişikliği iptal edildi.');
      await invalidateByPrefix(client, '/api/prices');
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
        title={`${formatDate(version.validFrom)} tarihli fiyat iptal edilecek. Kayıt silinmez, "İptal edildi" olarak işaretlenir; herkese bildirim gider. Yürürlüğe girmiş fiyat iptal edilemez.`}
      />
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form form={form} layout="vertical" onFinish={onFinish} requiredMark={false}>
        <Form.Item
          label="Gerekçe"
          name="reason"
          rules={[
            { required: true, whitespace: true, message: 'Gerekçe zorunludur.' },
            { min: 3, message: 'Gerekçe en az 3 karakter olmalı.' },
          ]}
        >
          <Input.TextArea rows={3} maxLength={300} showCount />
        </Form.Item>
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" danger htmlType="submit" loading={voidVersion.isPending}>
            İptal et
          </Button>
        </Space>
      </Form>
    </>
  );
}
