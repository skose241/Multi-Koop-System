import { useQueryClient } from '@tanstack/react-query';
import { Alert, App, Button, Form, Input, Modal, Space } from 'antd';
import { useState } from 'react';
import { useOpenCashDay } from '../../api/generated/endpoints/kasa/kasa';
import { MoneyInput } from '../../components/MoneyInput';
import { describeError } from '../../lib/errorMessages';
import { parseMoney } from '../../lib/moneyInput';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { useSingleFlight } from '../vet/useSingleFlight';
import { refreshCashOnError } from './cashErrors';
import { COUNT_LIMITS, amountToInputText, previewDifference } from './cashMath';
import { DifferenceText } from './DaySummary';
import { Money } from '../../components/Money';

/** Gün açma (açılış sayımı). Önceki kapanış tutarı öneri olarak dolu gelir; fark gösterilir ama engel değildir. */
export function OpenDayModal({
  open,
  suggested,
  onClose,
}: {
  open: boolean;
  suggested: number | string | null | undefined;
  onClose: () => void;
}) {
  return (
    <Modal open={open} title="Kasa gününü aç" footer={null} onCancel={onClose} destroyOnHidden>
      <OpenForm suggested={suggested} onClose={onClose} />
    </Modal>
  );
}

function OpenForm({
  suggested,
  onClose,
}: {
  suggested: number | string | null | undefined;
  onClose: () => void;
}) {
  const client = useQueryClient();
  const { message } = App.useApp();
  const open = useOpenCashDay();
  const guard = useSingleFlight();
  const [amount, setAmount] = useState(amountToInputText(suggested));
  const [note, setNote] = useState('');
  const [amountError, setAmountError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const parsed = parseMoney(amount, COUNT_LIMITS);
  const diff =
    parsed.ok && suggested !== null && suggested !== undefined
      ? previewDifference(parsed.value, suggested)
      : null;

  const submit = async () => {
    setError(null);
    if (!parsed.ok) {
      setAmountError(parsed.error);
      return;
    }
    setAmountError(null);
    try {
      await open.mutateAsync({
        data: { openingAmount: parsed.value, note: note.trim() === '' ? null : note.trim() },
      });
      void message.success('Kasa günü açıldı.');
      await invalidateByPrefix(client, '/api/cash');
      onClose();
    } catch (e) {
      refreshCashOnError(client, e);
      setError(describeError(e));
    }
  };

  return (
    <Form layout="vertical" requiredMark={false} onFinish={() => void guard(submit)}>
      <Form.Item
        label="Kasadaki nakit (açılış sayımı)"
        validateStatus={amountError ? 'error' : undefined}
        help={amountError ?? 'Kasadaki parayı sayıp girin; 0 olabilir.'}
      >
        <MoneyInput
          aria-label="Açılış tutarı"
          value={amount}
          onChange={setAmount}
          limits={COUNT_LIMITS}
        />
      </Form.Item>
      {suggested !== null && suggested !== undefined && (
        <Alert
          type={diff && diff.cents !== 0n ? 'warning' : 'info'}
          showIcon
          style={{ marginBottom: 16 }}
          title={
            <span>
              Önceki kapanış sayımı: <Money value={suggested} />.
              {diff && (
                <>
                  {' '}
                  Fark: <DifferenceText value={diff.amount} />
                </>
              )}
              {diff && diff.cents !== 0n && ' Fark engel değildir; gün raporunda görünür.'}
            </span>
          }
        />
      )}
      <Form.Item label="Not (isteğe bağlı)">
        <Input
          aria-label="Açılış notu"
          maxLength={300}
          value={note}
          onChange={(e) => setNote(e.target.value)}
        />
      </Form.Item>
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" htmlType="submit" loading={open.isPending}>
          Günü aç
        </Button>
      </Space>
    </Form>
  );
}
