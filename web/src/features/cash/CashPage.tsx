import { Alert, Button, Card, Space, Table } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useListAdvanceRequests } from '../../api/generated/endpoints/avans/avans';
import { useGetCurrentCashDay } from '../../api/generated/endpoints/kasa/kasa';
import type { AdvanceRequestDto, CashDayDetailDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDate } from '../../lib/format';
import { turkeyToday } from '../../lib/turkeyTime';
import { lastPayableDayLabel } from '../advance/advanceDates';
import { useRequestSubmit } from '../vet/useRequestSubmit';
import { CloseDayModal } from './CloseDayModal';
import { DaySummary, MovementsTable } from './DaySummary';
import { MovementModal } from './MovementModal';
import { OpenDayModal } from './OpenDayModal';
import { PayAdvanceModal } from './PayAdvanceModal';
import { useKeyedRequestIds } from './useKeyedRequestIds';

type Dialog = 'open' | 'close' | 'movement' | null;

/** Kasiyer görünümü: gün aç/kapat, hareketler, elle giriş/çıkış ve onaylı avans ödemesi. */
export default function CashPage() {
  const { hasPermission } = useAuth();
  const canManageDay = hasPermission(P.CashDayManage);
  const canMove = hasPermission(P.CashMovementCreate);
  const canPayout = hasPermission(P.AdvancePayout);
  const current = useGetCurrentCashDay();
  const [dialog, setDialog] = useState<Dialog>(null);
  const [paying, setPaying] = useState<AdvanceRequestDto | null>(null);
  const [closed, setClosed] = useState<CashDayDetailDto | null>(null);
  const movementSubmit = useRequestSubmit();
  const payIds = useKeyedRequestIds();

  const data = current.data?.data;
  const open = data?.open ?? null;
  const stale = open !== null && open.day.businessDate !== turkeyToday();

  const openCloseDialog = () => {
    setPaying(null);
    setDialog('close');
  };
  const openOpenDialog = () => {
    setPaying(null);
    setDialog('open');
  };

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      {current.error && <Alert type="error" showIcon title={describeError(current.error)} />}
      {closed && (
        <Alert
          type={Number(closed.day.difference) === 0 ? 'success' : 'warning'}
          showIcon
          closable
          onClose={() => setClosed(null)}
          title={`Kasa günü kapandı (${formatDate(closed.day.businessDate)}).`}
          description={<DaySummary day={closed.day} />}
        />
      )}
      {!current.isPending && !open && (
        <Card title="Kasa">
          <Space orientation="vertical">
            <span>Açık kasa günü yok. Avans ödemesi ve kasa hareketi için önce günü açın.</span>
            {canManageDay && (
              <Button type="primary" onClick={openOpenDialog}>
                Gün aç
              </Button>
            )}
          </Space>
        </Card>
      )}
      {open && (
        <Card
          title={`Açık kasa günü · ${formatDate(open.day.businessDate)}`}
          loading={current.isPending}
          extra={
            <Space>
              {canMove && (
                <Button disabled={stale} onClick={() => setDialog('movement')}>
                  Elle giriş / çıkış
                </Button>
              )}
              {canManageDay && (
                <Button type="primary" danger onClick={() => setDialog('close')}>
                  Günü kapat
                </Button>
              )}
            </Space>
          }
        >
          <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
            {stale && (
              <Alert
                type="warning"
                showIcon
                title={`Önceki kasa günü kapanmamış (${formatDate(open.day.businessDate)}); önce o günü kapatın.`}
                description="Günü kapatana kadar yeni hareket ve avans ödemesi yapılamaz."
                action={
                  canManageDay && (
                    <Button size="small" type="primary" onClick={openCloseDialog}>
                      Günü kapat
                    </Button>
                  )
                }
              />
            )}
            <DaySummary day={open.day} />
            <MovementsTable movements={open.movements} />
          </Space>
        </Card>
      )}
      {canPayout && <ApprovedAdvances onPay={setPaying} dayOpen={open !== null && !stale} />}
      <OpenDayModal
        open={dialog === 'open'}
        suggested={data?.suggestedOpeningAmount}
        onClose={() => setDialog(null)}
      />
      <CloseDayModal
        day={dialog === 'close' ? (open?.day ?? null) : null}
        onClose={() => setDialog(null)}
        onClosed={setClosed}
      />
      <MovementModal
        open={dialog === 'movement'}
        expected={open?.day.expectedAmount}
        submit={movementSubmit}
        onClose={() => setDialog(null)}
        onCloseDay={canManageDay ? openCloseDialog : undefined}
        onOpenDay={canManageDay ? openOpenDialog : undefined}
      />
      <PayAdvanceModal
        advance={paying}
        expectedCash={stale ? undefined : open?.day.expectedAmount}
        ids={payIds}
        onClose={() => setPaying(null)}
        onCloseDay={canManageDay ? openCloseDialog : undefined}
        onOpenDay={canManageDay ? openOpenDialog : undefined}
      />
    </Space>
  );
}

function ApprovedAdvances({
  onPay,
  dayOpen,
}: {
  onPay: (a: AdvanceRequestDto) => void;
  dayOpen: boolean;
}) {
  const list = useListAdvanceRequests({ status: 'Approved', pageSize: 50 });
  return (
    <Card title="Ödenecek onaylı avanslar">
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        {list.error && <Alert type="error" showIcon title={describeError(list.error)} />}
        {!dayOpen && !list.isPending && (
          <Alert type="info" showIcon title="Ödeme için bugüne ait açık bir kasa günü gerekir." />
        )}
        <Table<AdvanceRequestDto>
          rowKey="id"
          size="small"
          loading={list.isPending}
          pagination={false}
          dataSource={list.data?.data.items ?? []}
          locale={{ emptyText: 'Ödenecek onaylı avans yok' }}
          columns={[
            { title: 'Hane', render: (_, r) => `${r.memberNo} · ${r.householdName}` },
            { title: 'Tutar', align: 'right', render: (_, r) => <Money value={r.amount} /> },
            {
              title: 'Son ödeme günü',
              render: (_, r) => lastPayableDayLabel(r.expiresAt) ?? '-',
            },
            {
              title: '',
              render: (_, r) => (
                <Space>
                  {r.canPay && (
                    <Button size="small" type="primary" onClick={() => onPay(r)}>
                      Öde
                    </Button>
                  )}
                  <Link to={`/avans/${r.id}`}>Ayrıntı</Link>
                </Space>
              ),
            },
          ]}
        />
      </Space>
    </Card>
  );
}
