import { Alert, App, Button, Form, Modal, Select, Space } from 'antd';
import { useState } from 'react';
import {
  useCancelReservation,
  useChangeReservationOperator,
  useListMachineOperators,
  useMarkReservationNotUsed,
  useRejectReservation,
} from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import type { ReservationDto } from '../../api/generated/model';
import { ReasonModal } from '../vet/ReasonModal';
import { useSingleFlight } from '../vet/useSingleFlight';
import { useRefreshReservations } from './access';
import { ApproveModal } from './ApproveModal';
import { describeReservationError } from './labels';
import { UsageModal, type UsageMode } from './UsageModal';

type Action =
  'approve' | 'reject' | 'cancel' | 'operator' | 'complete' | 'notUsed' | 'undo' | 'correct';

/**
 * Bir rezervasyon için işlem düğmeleri; yalnızca sunucunun DTO'da verdiği `can*` bayraklarına göre görünür.
 * Bayrağı olmayan (ör. salt okur yönetim kurulu) kullanıcıya hiçbir düğme çıkmaz.
 */
export function ReservationActions({
  reservation: r,
  size = 'small',
}: {
  reservation: ReservationDto;
  size?: 'small' | 'middle';
}) {
  const { message } = App.useApp();
  const refresh = useRefreshReservations();
  const reject = useRejectReservation();
  const cancel = useCancelReservation();
  const notUsed = useMarkReservationNotUsed();
  const [action, setAction] = useState<Action | null>(null);
  const close = () => setAction(null);
  const pending = r.status === 'Pending';
  const completed = r.status === 'Completed';

  const done = async (text: string) => {
    void message.success(text);
    await refresh();
  };

  return (
    <>
      <Space size={4} wrap>
        {r.canApprove && (
          <Button size={size} type="primary" onClick={() => setAction('approve')}>
            Onayla
          </Button>
        )}
        {r.canApprove && pending && (
          <Button size={size} danger onClick={() => setAction('reject')}>
            Reddet
          </Button>
        )}
        {r.canChangeOperator && (
          <Button size={size} onClick={() => setAction('operator')}>
            Operatörü değiştir
          </Button>
        )}
        {r.canComplete && (
          <Button size={size} type="primary" onClick={() => setAction('complete')}>
            Kullanım saatini gir
          </Button>
        )}
        {r.canMarkNotUsed && !completed && (
          <Button size={size} onClick={() => setAction('notUsed')}>
            Kullanılmadı
          </Button>
        )}
        {r.canCorrect && (
          <Button size={size} onClick={() => setAction('correct')}>
            Kullanımı düzelt
          </Button>
        )}
        {r.canMarkNotUsed && completed && (
          <Button size={size} danger onClick={() => setAction('undo')}>
            Kullanımı geri al
          </Button>
        )}
        {r.canCancel && (
          <Button size={size} danger onClick={() => setAction('cancel')}>
            İptal et
          </Button>
        )}
      </Space>
      <ApproveModal reservation={action === 'approve' ? r : null} onClose={close} />
      <UsageModal
        reservation={action === 'complete' || action === 'correct' ? r : null}
        mode={(action === 'correct' ? 'correct' : 'complete') as UsageMode}
        onClose={close}
      />
      <OperatorModal reservation={action === 'operator' ? r : null} onClose={close} />
      <ReasonModal
        open={action === 'reject'}
        title="Talebi reddet"
        okText="Reddet"
        danger
        reasonLabel="Red gerekçesi"
        info="Gerekçe çiftçiye uygulama içi bildirimde gösterilir; SMS ve push bildiriminde yazmaz."
        onSubmit={async (reason) => {
          await reject.mutateAsync({ id: r.id, data: { reason } });
          await done('Talep reddedildi.');
        }}
        onClose={close}
      />
      <ReasonModal
        open={action === 'cancel'}
        title="Rezervasyonu iptal et"
        okText="İptal et"
        danger
        reasonLabel="İptal gerekçesi"
        info="Çalışan iptali gerekçeyle yapılır; haneye bildirim gider."
        onSubmit={async (reason) => {
          await cancel.mutateAsync({ id: r.id, data: { reason } });
          await done('Rezervasyon iptal edildi.');
        }}
        onClose={close}
      />
      <ReasonModal
        open={action === 'notUsed'}
        title="Kullanılmadı olarak işaretle"
        okText="Kullanılmadı"
        reasonLabel="Gerekçe"
        optional
        info="İş yapılmadı; borç yazılmaz."
        onSubmit={async (reason) => {
          await notUsed.mutateAsync({ id: r.id, data: { reason: reason === '' ? null : reason } });
          await done('Rezervasyon "kullanılmadı" olarak işaretlendi.');
        }}
        onClose={close}
      />
      <ReasonModal
        open={action === 'undo'}
        title="Kullanımı geri al"
        okText="Geri al"
        danger
        reasonLabel="Geri alma gerekçesi"
        info="Cari hesaptaki borç ters kayıtla geri alınır ve rezervasyon 'kullanılmadı' olur. Gerekçe zorunludur."
        onSubmit={async (reason) => {
          await notUsed.mutateAsync({ id: r.id, data: { reason } });
          await done('Kullanım geri alındı; borç ters kayıtla düzeltildi.');
        }}
        onClose={close}
      />
    </>
  );
}

function OperatorModal({
  reservation,
  onClose,
}: {
  reservation: ReservationDto | null;
  onClose: () => void;
}) {
  return (
    <Modal
      open={reservation !== null}
      title="Operatörü değiştir"
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      {reservation && <OperatorForm reservation={reservation} onClose={onClose} />}
    </Modal>
  );
}

function OperatorForm({
  reservation: r,
  onClose,
}: {
  reservation: ReservationDto;
  onClose: () => void;
}) {
  const { message } = App.useApp();
  const refresh = useRefreshReservations();
  const change = useChangeReservationOperator();
  const guard = useSingleFlight();
  const operators = useListMachineOperators({
    startAt: r.startAt,
    endAt: r.endAt,
    exceptReservationId: r.id,
  });
  const [operatorId, setOperatorId] = useState<string | undefined>(undefined);
  const [error, setError] = useState<unknown>(null);
  const [fieldError, setFieldError] = useState<string | null>(null);
  const [pending, setPending] = useState(false);

  const submit = async () => {
    setError(null);
    if (!operatorId) {
      setFieldError('Operatör seçin.');
      return;
    }
    setFieldError(null);
    setPending(true);
    try {
      await change.mutateAsync({ id: r.id, data: { operatorUserId: operatorId } });
      void message.success('Operatör değiştirildi.');
      await refresh();
      onClose();
    } catch (e) {
      setError(e);
    } finally {
      setPending(false);
    }
  };

  return (
    <Form layout="vertical" requiredMark={false} onFinish={() => void guard(submit)}>
      <p>
        Şimdiki operatör: <strong>{r.operatorName ?? '-'}</strong>
      </p>
      <Form.Item
        label="Yeni operatör"
        validateStatus={fieldError ? 'error' : undefined}
        help={fieldError ?? 'O saatte başka işi olan operatör seçilemez.'}
      >
        <Select
          aria-label="Yeni operatör"
          style={{ width: '100%' }}
          loading={operators.isPending}
          placeholder="Operatör seçin"
          value={operatorId}
          options={(operators.data?.data ?? []).map((o) => ({
            value: o.userId,
            disabled: o.isBusy,
            label: o.isBusy ? `${o.fullName} (meşgul)` : o.fullName,
          }))}
          onChange={setOperatorId}
        />
      </Form.Item>
      {error != null && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title={describeReservationError(error)}
        />
      )}
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" htmlType="submit" loading={pending}>
          Operatörü değiştir
        </Button>
      </Space>
    </Form>
  );
}
