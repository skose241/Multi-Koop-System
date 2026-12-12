import { useQueryClient } from '@tanstack/react-query';
import { App, Button, Form, Input, Modal, Segmented, Space } from 'antd';
import { useState } from 'react';
import { useRecordCashMovement } from '../../api/generated/endpoints/kasa/kasa';
import { Money } from '../../components/Money';
import { MoneyInput } from '../../components/MoneyInput';
import { parseMoney } from '../../lib/moneyInput';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import type { useRequestSubmit } from '../vet/useRequestSubmit';
import { refreshCashOnError } from './cashErrors';
import { CashErrorAlert } from './CashErrorAlert';
import { MOVEMENT_LIMITS } from './cashMath';

type ManualType = 'ManualIn' | 'ManualOut';

/** Elle kasa girişi/çıkışı. Açıklama zorunlu. İstemci UUID'si sayfada tutulur (pencere kapansa da korunur). */
export function MovementModal({
  open,
  expected,
  submit,
  onClose,
  onCloseDay,
  onOpenDay,
}: {
  open: boolean;
  expected: number | string | undefined;
  submit: ReturnType<typeof useRequestSubmit>;
  onClose: () => void;
  onCloseDay?: () => void;
  onOpenDay?: () => void;
}) {
  return (
    <Modal
      open={open}
      title="Kasaya elle giriş / çıkış"
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      <MovementForm
        expected={expected}
        submit={submit}
        onClose={onClose}
        onCloseDay={onCloseDay}
        onOpenDay={onOpenDay}
      />
    </Modal>
  );
}

function MovementForm({
  expected,
  submit,
  onClose,
  onCloseDay,
  onOpenDay,
}: {
  expected: number | string | undefined;
  submit: ReturnType<typeof useRequestSubmit>;
  onClose: () => void;
  onCloseDay?: () => void;
  onOpenDay?: () => void;
}) {
  const client = useQueryClient();
  const { message } = App.useApp();
  const record = useRecordCashMovement();
  const [type, setType] = useState<ManualType>('ManualIn');
  const [amount, setAmount] = useState('');
  const [description, setDescription] = useState('');
  const [errors, setErrors] = useState<{ amount?: string; description?: string }>({});
  const [error, setError] = useState<unknown>(null);

  const onFinish = async () => {
    setError(null);
    const parsed = parseMoney(amount, MOVEMENT_LIMITS);
    const text = description.trim();
    setErrors({
      amount: parsed.ok ? undefined : parsed.error,
      description:
        text.length < 3 || text.length > 300 ? 'Açıklama zorunludur (3-300 karakter).' : undefined,
    });
    if (!parsed.ok || text.length < 3 || text.length > 300) return;
    try {
      const result = await submit.run((clientId) =>
        record.mutateAsync({ data: { clientId, type, amount: parsed.value, description: text } }),
      );
      if (!result) return;
      submit.renew();
      void message.success(
        result.data.alreadyExisted
          ? 'Bu hareket daha önce zaten kaydedilmişti.'
          : 'Kasa hareketi kaydedildi.',
      );
      await invalidateByPrefix(client, '/api/cash');
      onClose();
    } catch (e) {
      refreshCashOnError(client, e);
      setError(e);
    }
  };

  return (
    <Form layout="vertical" requiredMark={false} onFinish={() => void onFinish()}>
      <Form.Item label="Tür">
        <Segmented<ManualType>
          value={type}
          onChange={setType}
          options={[
            { value: 'ManualIn', label: 'Kasaya giriş' },
            { value: 'ManualOut', label: 'Kasadan çıkış' },
          ]}
        />
      </Form.Item>
      <Form.Item
        label="Tutar"
        validateStatus={errors.amount ? 'error' : undefined}
        help={errors.amount}
        extra={
          type === 'ManualOut' && expected !== undefined ? (
            <span>
              Kasadaki beklenen nakit: <Money value={expected} />. Çıkış bundan büyük olamaz.
            </span>
          ) : undefined
        }
      >
        <MoneyInput
          aria-label="Tutar"
          value={amount}
          onChange={setAmount}
          limits={MOVEMENT_LIMITS}
        />
      </Form.Item>
      <Form.Item
        label="Açıklama"
        validateStatus={errors.description ? 'error' : undefined}
        help={errors.description}
      >
        <Input.TextArea
          aria-label="Açıklama"
          rows={2}
          maxLength={300}
          showCount
          value={description}
          onChange={(e) => setDescription(e.target.value)}
        />
      </Form.Item>
      <CashErrorAlert
        error={error}
        onCloseDay={onCloseDay}
        onOpenDay={onOpenDay}
        style={{ marginBottom: 16 }}
      />
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" htmlType="submit" loading={submit.pending}>
          Kaydet
        </Button>
      </Space>
    </Form>
  );
}
