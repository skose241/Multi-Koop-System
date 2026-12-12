import { useQueryClient } from '@tanstack/react-query';
import { App, Button, Descriptions, Modal, Space } from 'antd';
import { useState } from 'react';
import { ApiError } from '../../api/errors';
import { usePayAdvance } from '../../api/generated/endpoints/avans/avans';
import type { AdvanceRequestDto } from '../../api/generated/model';
import { Money } from '../../components/Money';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { lastPayableDayLabel } from '../advance/advanceDates';
import { useSingleFlight } from '../vet/useSingleFlight';
import { CashErrorAlert } from './CashErrorAlert';
import type { KeyedRequestIds } from './useKeyedRequestIds';

/** Onaylı avans ödeme penceresi (kasadan nakit çıkışı). `clientRequestId` avans başına sabittir; tekrar güvenlidir. */
export function PayAdvanceModal({
  advance,
  ids,
  onClose,
  onCloseDay,
  onOpenDay,
}: {
  advance: AdvanceRequestDto | null;
  ids: KeyedRequestIds;
  onClose: () => void;
  onCloseDay?: () => void;
  onOpenDay?: () => void;
}) {
  return (
    <Modal
      open={advance !== null}
      title="Avansı öde"
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      {advance && (
        <PayForm
          advance={advance}
          ids={ids}
          onClose={onClose}
          onCloseDay={onCloseDay}
          onOpenDay={onOpenDay}
        />
      )}
    </Modal>
  );
}

function PayForm({
  advance,
  ids,
  onClose,
  onCloseDay,
  onOpenDay,
}: {
  advance: AdvanceRequestDto;
  ids: KeyedRequestIds;
  onClose: () => void;
  onCloseDay?: () => void;
  onOpenDay?: () => void;
}) {
  const client = useQueryClient();
  const { message } = App.useApp();
  const pay = usePayAdvance();
  const guard = useSingleFlight();
  const [error, setError] = useState<unknown>(null);
  const [pending, setPending] = useState(false);
  const key = `pay:${advance.id}`;

  const submit = async () => {
    setError(null);
    setPending(true);
    try {
      const result = await pay.mutateAsync({
        id: advance.id,
        data: { clientRequestId: ids.get(key) },
      });
      ids.renew(key);
      void message.success(
        result.data.alreadyExisted
          ? 'Bu ödeme daha önce zaten kaydedilmişti; ikinci kez yazılmadı.'
          : 'Avans ödemesi kaydedildi.',
      );
      await Promise.all([
        invalidateByPrefix(client, '/api/advance'),
        invalidateByPrefix(client, '/api/cash'),
        invalidateByPrefix(client, '/api/ledger'),
        invalidateByPrefix(client, '/api/settlement'),
      ]);
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.code === 'client_id_conflict') ids.renew(key);
      setError(e);
    } finally {
      setPending(false);
    }
  };

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Descriptions column={1} size="small" bordered>
        <Descriptions.Item label="Hane">
          {advance.memberNo} · {advance.householdName}
        </Descriptions.Item>
        <Descriptions.Item label="Ödenecek tutar">
          <strong>
            <Money value={advance.amount} />
          </strong>{' '}
          (nakit)
        </Descriptions.Item>
        <Descriptions.Item label="Son ödeme günü">
          {lastPayableDayLabel(advance.expiresAt) ?? '-'}
        </Descriptions.Item>
      </Descriptions>
      <div>
        Bu tutar kasadan çıkış olarak yazılır ve hanenin cari hesabına işlenir. Parayı teslim
        etmeden önce onaylayın.
      </div>
      <CashErrorAlert error={error} onCloseDay={onCloseDay} onOpenDay={onOpenDay} />
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" loading={pending} onClick={() => void guard(submit)}>
          Ödemeyi yap
        </Button>
      </Space>
    </Space>
  );
}
