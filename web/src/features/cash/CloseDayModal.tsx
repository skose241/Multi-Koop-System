import { useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Descriptions, Form, Input, Modal, Space } from 'antd';
import { useState } from 'react';
import { useCloseCashDay } from '../../api/generated/endpoints/kasa/kasa';
import type { CashDayDetailDto, CashDayDto } from '../../api/generated/model';
import { Money } from '../../components/Money';
import { MoneyInput } from '../../components/MoneyInput';
import { describeError } from '../../lib/errorMessages';
import { parseMoney } from '../../lib/moneyInput';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { useSingleFlight } from '../vet/useSingleFlight';
import { refreshCashOnError } from './cashErrors';
import { COUNT_LIMITS, previewDifference } from './cashMath';
import { DifferenceText } from './DaySummary';

/** Gün sonu kapanışı: sayılan tutar, beklenen ve fark (önizleme) görünür; kapanış onayla yapılır. */
export function CloseDayModal({
  day,
  onClose,
  onClosed,
}: {
  day: CashDayDto | null;
  onClose: () => void;
  onClosed: (result: CashDayDetailDto) => void;
}) {
  return (
    <Modal
      open={day !== null}
      title="Kasa gününü kapat"
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      {day && <CloseForm day={day} onClose={onClose} onClosed={onClosed} />}
    </Modal>
  );
}

function CloseForm({
  day,
  onClose,
  onClosed,
}: {
  day: CashDayDto;
  onClose: () => void;
  onClosed: (result: CashDayDetailDto) => void;
}) {
  const client = useQueryClient();
  const close = useCloseCashDay();
  const guard = useSingleFlight();
  const [counted, setCounted] = useState('');
  const [note, setNote] = useState('');
  const [countedError, setCountedError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const parsed = parseMoney(counted, COUNT_LIMITS);
  const diff = parsed.ok ? previewDifference(parsed.value, day.expectedAmount) : null;

  const submit = async () => {
    setError(null);
    if (!parsed.ok) {
      setCountedError(parsed.error);
      return;
    }
    setCountedError(null);
    try {
      const res = await close.mutateAsync({
        id: day.id,
        data: { countedAmount: parsed.value, note: note.trim() === '' ? null : note.trim() },
      });
      await invalidateByPrefix(client, '/api/cash');
      onClosed(res.data);
      onClose();
    } catch (e) {
      refreshCashOnError(client, e);
      setError(describeError(e));
    }
  };

  return (
    <Form layout="vertical" requiredMark={false} onFinish={() => void guard(submit)}>
      <Descriptions column={1} size="small" bordered style={{ marginBottom: 16 }}>
        <Descriptions.Item label="Beklenen nakit">
          <strong>
            <Money value={day.expectedAmount} />
          </strong>
        </Descriptions.Item>
      </Descriptions>
      <Form.Item
        label="Sayılan nakit"
        validateStatus={countedError ? 'error' : undefined}
        help={countedError ?? 'Kasadaki parayı sayıp girin.'}
      >
        <MoneyInput
          aria-label="Sayılan tutar"
          value={counted}
          onChange={setCounted}
          limits={COUNT_LIMITS}
        />
      </Form.Item>
      {diff && (
        <Alert
          type={diff.cents === 0n ? 'success' : 'warning'}
          showIcon
          style={{ marginBottom: 16 }}
          title={
            <span data-testid="close-difference">
              Fark (sayılan - beklenen): <DifferenceText value={diff.amount} />
            </span>
          }
          description={
            diff.cents === 0n
              ? undefined
              : 'Fark olsa da gün kapanır; fark kayda geçer ve raporda görünür.'
          }
        />
      )}
      <Form.Item label="Not (isteğe bağlı)">
        <Input
          aria-label="Kapanış notu"
          maxLength={300}
          value={note}
          onChange={(e) => setNote(e.target.value)}
        />
      </Form.Item>
      <Alert
        type="info"
        showIcon
        style={{ marginBottom: 16 }}
        title="Gün kapandıktan sonra gün ve hareketleri değiştirilemez."
      />
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" danger htmlType="submit" loading={close.isPending}>
          Günü kapat
        </Button>
      </Space>
    </Form>
  );
}
