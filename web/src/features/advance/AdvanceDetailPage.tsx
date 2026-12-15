import { useQueryClient } from '@tanstack/react-query';
import { Alert, App, Button, Card, Descriptions, Form, Input, Modal, Space, Tag } from 'antd';
import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { ApiError } from '../../api/errors';
import {
  useApproveAdvance,
  useCancelAdvance,
  useGetAdvanceRequest,
  useRejectAdvance,
  useReverseAdvancePayment,
} from '../../api/generated/endpoints/avans/avans';
import type { AdvanceRequestDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDateTime } from '../../lib/format';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { refreshCashOnError } from '../cash/cashErrors';
import { PayAdvanceModal } from '../cash/PayAdvanceModal';
import { useKeyedRequestIds } from '../cash/useKeyedRequestIds';
import { ReasonModal } from '../vet/ReasonModal';
import { useSingleFlight } from '../vet/useSingleFlight';
import { lastPayableDayLabel } from './advanceDates';
import { DecisionContext } from './DecisionContext';
import { AdvanceStatusTag, SelfApprovedTag } from './labels';

export const REVERSE_WARNING =
  'Bu işlem tutarı kasaya giriş olarak yazar; para kasaya iade edilmiş olmalı. Açık kasa günü gerekir.';

type Dialog = 'approve' | 'reject' | 'cancel' | 'reverse' | 'pay' | null;

/** Avans ayrıntısı + karar bağlamı + onay/red/iptal/ödeme/ödemeyi geri alma. */
export default function AdvanceDetailPage() {
  const { id = '' } = useParams();
  const { hasPermission } = useAuth();
  const client = useQueryClient();
  const { message } = App.useApp();
  const query = useGetAdvanceRequest(id);
  const [dialog, setDialog] = useState<Dialog>(null);
  const payIds = useKeyedRequestIds();
  const approve = useApproveAdvance();
  const reject = useRejectAdvance();
  const cancel = useCancelAdvance();
  const reverse = useReverseAdvancePayment();

  const detail = query.data?.data;
  const request = detail?.request;
  // Gerekçe yalnızca onaylayan (personel) olarak onaylı avansı iptalde zorunludur; talebi açan gerekçesiz iptal edebilir.
  const cancelReasonRequired = request?.status === 'Approved' && hasPermission(P.AdvanceApprove);
  const refresh = () =>
    Promise.all([
      invalidateByPrefix(client, '/api/advance'),
      invalidateByPrefix(client, '/api/cash'),
      invalidateByPrefix(client, '/api/ledger'),
      invalidateByPrefix(client, '/api/settlement'),
    ]);

  /** Eşzamanlı değişiklik: durum başka biri tarafından değiştiyse ayrıntı yenilenir, hata yine gösterilir. */
  const act = async (fn: () => Promise<unknown>, success: string) => {
    try {
      await fn();
    } catch (e) {
      refreshCashOnError(client, e);
      if (
        e instanceof ApiError &&
        (e.code === 'advance_invalid_state' || e.code === 'advance_expired')
      ) {
        await refresh();
      }
      throw e;
    }
    void message.success(success);
    await refresh();
  };

  if (query.error) {
    return (
      <Alert
        type="error"
        showIcon
        title={describeError(query.error)}
        action={<Link to="/avans">Listeye dön</Link>}
      />
    );
  }

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Card
        loading={query.isPending}
        title="Avans talebi"
        extra={<Link to="/avans">Listeye dön</Link>}
      >
        {request && (
          <>
            <RequestDescriptions request={request} />
            <Space wrap style={{ marginTop: 16 }}>
              {request.status === 'Requested' && hasPermission(P.AdvanceApprove) && (
                <>
                  <Button type="primary" onClick={() => setDialog('approve')}>
                    Onayla
                  </Button>
                  <Button danger onClick={() => setDialog('reject')}>
                    Reddet
                  </Button>
                </>
              )}
              {request.canCancel && (
                <Button onClick={() => setDialog('cancel')}>
                  {request.status === 'Approved' ? 'Onaylı avansı iptal et' : 'Talebi iptal et'}
                </Button>
              )}
              {request.canPay && hasPermission(P.AdvancePayout) && (
                <Button type="primary" onClick={() => setDialog('pay')}>
                  Öde
                </Button>
              )}
              {request.canReverse && (
                <Button danger onClick={() => setDialog('reverse')}>
                  Avans ödemesini geri al
                </Button>
              )}
            </Space>
          </>
        )}
      </Card>
      {detail?.context && <DecisionContext context={detail.context} />}

      <ApproveModal
        open={dialog === 'approve'}
        request={request}
        onClose={() => setDialog(null)}
        onSubmit={(note) =>
          act(() => approve.mutateAsync({ id, data: { note: note || null } }), 'Avans onaylandı.')
        }
      />
      <ReasonModal
        open={dialog === 'reject'}
        title="Avans talebini reddet"
        okText="Reddet"
        danger
        reasonLabel="Red gerekçesi"
        info="Gerekçe çiftçiye uygulama içinde gösterilir; SMS'e yazılmaz."
        onClose={() => setDialog(null)}
        onSubmit={(reason) =>
          act(() => reject.mutateAsync({ id, data: { reason } }), 'Talep reddedildi.')
        }
      />
      <ReasonModal
        open={dialog === 'cancel'}
        title={request?.status === 'Approved' ? 'Onaylı avansı iptal et' : 'Talebi iptal et'}
        okText="İptal et"
        danger
        reasonLabel="İptal gerekçesi"
        optional={!cancelReasonRequired}
        info={
          cancelReasonRequired
            ? 'Henüz ödenmemiş onaylı avans iptal edilir; çiftçiye bildirim gider. Onaylayan olarak iptalde gerekçe zorunludur.'
            : undefined
        }
        onClose={() => setDialog(null)}
        onSubmit={(reason) =>
          act(
            () => cancel.mutateAsync({ id, data: { reason: reason === '' ? null : reason } }),
            'Avans iptal edildi.',
          )
        }
      />
      <ReasonModal
        open={dialog === 'reverse'}
        title="Avans ödemesini geri al"
        okText="Ödemeyi geri al"
        danger
        info={<Alert type="warning" showIcon title={REVERSE_WARNING} />}
        onClose={() => setDialog(null)}
        onSubmit={(reason) =>
          act(() => reverse.mutateAsync({ id, data: { reason } }), 'Avans ödemesi geri alındı.')
        }
      />
      <PayAdvanceModal
        advance={dialog === 'pay' ? (request ?? null) : null}
        ids={payIds}
        onClose={() => setDialog(null)}
      />
    </Space>
  );
}

function RequestDescriptions({ request }: { request: AdvanceRequestDto }) {
  const { hasAnyPermission } = useAuth();
  return (
    <Descriptions column={{ xs: 1, md: 2 }} size="small" bordered>
      <Descriptions.Item label="Hane">
        {hasAnyPermission([P.LedgerView]) ? (
          <Link to={`/cari-hesap/${request.householdId}`}>
            {request.memberNo} · {request.householdName}
          </Link>
        ) : (
          `${request.memberNo} · ${request.householdName}`
        )}
      </Descriptions.Item>
      <Descriptions.Item label="Tutar">
        <strong>
          <Money value={request.amount} />
        </strong>
      </Descriptions.Item>
      <Descriptions.Item label="Durum">
        <Space size={4} wrap>
          <AdvanceStatusTag request={request} />
          <SelfApprovedTag request={request} />
        </Space>
      </Descriptions.Item>
      <Descriptions.Item label="Not">{request.note ?? '-'}</Descriptions.Item>
      <Descriptions.Item label="Talep eden">
        {request.requestedByName ?? '-'}{' '}
        {request.requestedOnBehalf && <Tag color="purple">Çiftçi adına</Tag>}
        <div style={{ color: '#8c8c8c' }}>{formatDateTime(request.requestedAt)}</div>
      </Descriptions.Item>
      {request.decidedByName && (
        <Descriptions.Item label="Karar">
          {request.decidedByName} · {formatDateTime(request.decidedAt)}
          {request.decisionNote && <div>{request.decisionNote}</div>}
        </Descriptions.Item>
      )}
      {request.status === 'Approved' && (
        <Descriptions.Item label="Son ödeme günü">
          {lastPayableDayLabel(request.expiresAt) ?? '-'}
          {request.isExpiredNow && <Tag style={{ marginLeft: 8 }}>Süresi doldu</Tag>}
        </Descriptions.Item>
      )}
      {request.status === 'Expired' && (
        <Descriptions.Item label="Süre doldu">
          {formatDateTime(request.expiredAt)}
        </Descriptions.Item>
      )}
      {request.cancelledAt && (
        <Descriptions.Item label="İptal">
          {request.cancelledByName ?? '-'} · {formatDateTime(request.cancelledAt)}
          {request.cancelReason && <div>{request.cancelReason}</div>}
        </Descriptions.Item>
      )}
      {request.paidAt && (
        <Descriptions.Item label="Ödeme">
          {request.paidByName ?? '-'} · {formatDateTime(request.paidAt)}
        </Descriptions.Item>
      )}
      {request.reversedAt && (
        <Descriptions.Item label="Ödemeyi geri alma">
          {request.reversedByName ?? '-'} · {formatDateTime(request.reversedAt)}
          {request.reverseReason && <div>{request.reverseReason}</div>}
        </Descriptions.Item>
      )}
    </Descriptions>
  );
}

function ApproveModal({
  open,
  request,
  onClose,
  onSubmit,
}: {
  open: boolean;
  request: AdvanceRequestDto | undefined;
  onClose: () => void;
  onSubmit: (note: string) => Promise<void>;
}) {
  const [note, setNote] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [pending, setPending] = useState(false);
  const guard = useSingleFlight();

  const submit = async () => {
    setError(null);
    setPending(true);
    try {
      await onSubmit(note.trim());
      setNote('');
      onClose();
    } catch (e) {
      setError(describeError(e));
    } finally {
      setPending(false);
    }
  };

  return (
    <Modal open={open} title="Avansı onayla" footer={null} onCancel={onClose} destroyOnHidden>
      {request && (
        <Alert
          type="info"
          showIcon
          style={{ marginBottom: 16 }}
          title={
            <span>
              {request.memberNo} · {request.householdName} için <Money value={request.amount} />{' '}
              onaylanacak. Onaydan sonra çiftçiye bildirim gider; kasiyer ödediğinde cari hesaba
              yazılır. Talebi kendiniz açtıysanız ya da kendi haneniz içinse kayıt "kendi talebini
              onayladı" olarak işaretlenir.
            </span>
          }
        />
      )}
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form layout="vertical" onFinish={() => void guard(submit)}>
        <Form.Item label="Not (isteğe bağlı)">
          <Input.TextArea
            aria-label="Onay notu"
            rows={2}
            maxLength={300}
            showCount
            value={note}
            onChange={(e) => setNote(e.target.value)}
          />
        </Form.Item>
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" htmlType="submit" loading={pending}>
            Onayla
          </Button>
        </Space>
      </Form>
    </Modal>
  );
}
