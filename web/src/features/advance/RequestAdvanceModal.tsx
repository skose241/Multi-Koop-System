import { useQueryClient } from '@tanstack/react-query';
import { Alert, App, Button, Form, Input, Modal, Space } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { ApiError } from '../../api/errors';
import { useRequestAdvance } from '../../api/generated/endpoints/avans/avans';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { MoneyInput } from '../../components/MoneyInput';
import { describeError } from '../../lib/errorMessages';
import { parseMoney } from '../../lib/moneyInput';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { MOVEMENT_LIMITS } from '../cash/cashMath';
import { HouseholdSearchSelect, type HouseholdChoice } from '../milk/HouseholdSearchSelect';
import type { useRequestSubmit } from '../vet/useRequestSubmit';

/**
 * Avans talebi. Personel (Advance.Request) çiftçi adına hane seçerek açar; yalnızca kendi hanesi için izni olan
 * (Advance.Request.Own) hane vermez. İstemci UUID'si (`submit`) liste sayfasında tutulur: pencere kapanıp açılsa
 * bile yanıtı kaybolan talep aynı kimlikle tekrar gönderilir.
 */
export function RequestAdvanceModal({
  open,
  submit,
  onClose,
}: {
  open: boolean;
  submit: ReturnType<typeof useRequestSubmit>;
  onClose: () => void;
}) {
  return (
    <Modal open={open} title="Avans talebi aç" footer={null} onCancel={onClose} destroyOnHidden>
      <RequestForm submit={submit} onClose={onClose} />
    </Modal>
  );
}

function RequestForm({
  submit,
  onClose,
}: {
  submit: ReturnType<typeof useRequestSubmit>;
  onClose: () => void;
}) {
  const { hasPermission } = useAuth();
  const onBehalf = hasPermission(P.AdvanceRequest);
  const client = useQueryClient();
  const { message } = App.useApp();
  const request = useRequestAdvance();
  const [household, setHousehold] = useState<HouseholdChoice | null>(null);
  const [amount, setAmount] = useState('');
  const [note, setNote] = useState('');
  const [errors, setErrors] = useState<{ household?: string; amount?: string }>({});
  const [serverError, setServerError] = useState<unknown>(null);

  const onFinish = async () => {
    setServerError(null);
    const parsed = parseMoney(amount, MOVEMENT_LIMITS);
    setErrors({
      household: onBehalf && !household ? 'Hane seçin.' : undefined,
      amount: parsed.ok ? undefined : parsed.error,
    });
    if (!parsed.ok || (onBehalf && !household)) return;
    try {
      const result = await submit.run((clientId) =>
        request.mutateAsync({
          data: {
            clientId,
            householdId: onBehalf ? household!.id : null,
            amount: parsed.value,
            note: note.trim() === '' ? null : note.trim(),
          },
        }),
      );
      if (!result) return;
      submit.renew();
      void message.success(
        result.data.alreadyExisted
          ? 'Bu talep daha önce zaten açılmıştı.'
          : 'Avans talebi açıldı; onay bekliyor.',
      );
      await invalidateByPrefix(client, '/api/advance');
      onClose();
    } catch (e) {
      setServerError(e);
    }
  };

  return (
    <Form layout="vertical" requiredMark={false} onFinish={() => void onFinish()}>
      {onBehalf && (
        <>
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            title="Talep çiftçi adına açılır; işlemi yapan siz, adına yapılan hane olarak kaydedilir."
          />
          <Form.Item
            label="Hane"
            validateStatus={errors.household ? 'error' : undefined}
            help={errors.household ?? 'Yalnızca aktif haneler seçilebilir.'}
          >
            <HouseholdSearchSelect value={household} onChange={setHousehold} />
          </Form.Item>
        </>
      )}
      <Form.Item
        label="Tutar"
        validateStatus={errors.amount ? 'error' : undefined}
        help={
          errors.amount ?? 'Tutara sınır yoktur; onaylayan hanenin bakiyesine bakarak karar verir.'
        }
      >
        <MoneyInput
          aria-label="Tutar"
          value={amount}
          onChange={setAmount}
          limits={MOVEMENT_LIMITS}
        />
      </Form.Item>
      <Form.Item label="Not">
        <Input.TextArea
          aria-label="Not"
          rows={2}
          maxLength={300}
          showCount
          value={note}
          onChange={(e) => setNote(e.target.value)}
        />
      </Form.Item>
      {serverError != null && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title={describeError(serverError)}
          description={
            serverError instanceof ApiError && serverError.existingAdvanceId ? (
              <Link to={`/avans/${serverError.existingAdvanceId}`}>Mevcut talebi aç</Link>
            ) : undefined
          }
        />
      )}
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" htmlType="submit" loading={submit.pending}>
          Talebi aç
        </Button>
      </Space>
    </Form>
  );
}
