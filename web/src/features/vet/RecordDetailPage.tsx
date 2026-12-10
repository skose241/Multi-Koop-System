import { useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  App,
  Button,
  Card,
  Descriptions,
  Skeleton,
  Space,
  Table,
  Tag,
  Typography,
} from 'antd';
import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import {
  useCancelVetPayment,
  useCancelVetRecord,
  useGetVetRecord,
} from '../../api/generated/endpoints/veteriner/veteriner';
import type { VetLineDto, VetRecordPaymentRefDto, VetRevisionDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatDateTime, formatQuantity, formatUnitPrice } from '../../lib/format';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { CorrectRecordModal } from './CorrectRecordModal';
import {
  PaymentStatusTag,
  checkKindLabel,
  itemKindLabel,
  paymentMethodLabel,
  unitLabel,
} from './labels';
import { PartyLabel } from './PartyLabel';
import { ReasonModal } from './ReasonModal';

export default function RecordDetailPage() {
  const { id = '' } = useParams();
  const { hasPermission } = useAuth();
  const client = useQueryClient();
  const { message } = App.useApp();
  const { data, isPending, error } = useGetVetRecord(id);
  const [correctOpen, setCorrectOpen] = useState(false);
  const [cancelOpen, setCancelOpen] = useState(false);
  const [cancelPayment, setCancelPayment] = useState<VetRecordPaymentRefDto | null>(null);
  const cancelRecord = useCancelVetRecord();
  const cancelPay = useCancelVetPayment();

  if (isPending) return <Skeleton active />;
  if (error || !data) return <Alert type="error" showIcon title={describeError(error)} />;
  const d = data.data;
  const s = d.summary;
  const cancelled = s.status === 'Cancelled';
  const canManage = hasPermission(P.VetRecordsManage) && !cancelled;
  const canPay = hasPermission(P.VetMarkPaid);
  const hasActivePayments = d.payments.some((p) => !p.isCancelled);

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Card
        title={
          <span>
            İşlem · {formatDateTime(s.performedAt)}{' '}
            {cancelled ? <Tag>İptal edildi</Tag> : <PaymentStatusTag status={s.paymentStatus} />}
          </span>
        }
        extra={
          <Space wrap>
            {canPay && !cancelled && Number(s.outstanding) > 0 && (
              <Link
                to="/veteriner/odemeler"
                state={{
                  party: {
                    kind: s.customer.kind,
                    id: s.customer.householdId ?? s.customer.customerId,
                    label: s.customer.name,
                  },
                }}
              >
                <Button>Ödeme al</Button>
              </Link>
            )}
            {canManage && <Button onClick={() => setCorrectOpen(true)}>Düzelt</Button>}
            {canManage && (
              <Button danger onClick={() => setCancelOpen(true)}>
                İşlemi iptal et
              </Button>
            )}
          </Space>
        }
      >
        {cancelled && (
          <Alert
            type="warning"
            showIcon
            style={{ marginBottom: 16 }}
            title={`İşlem iptal edildi (${formatDateTime(d.cancelledAt)}).`}
            description={d.cancelReason ? `Gerekçe: ${d.cancelReason}` : undefined}
          />
        )}
        <Descriptions column={{ xs: 1, md: 2 }} bordered size="small">
          <Descriptions.Item label="Müşteri">
            <PartyLabel party={s.customer} showPhone />
          </Descriptions.Item>
          <Descriptions.Item label="Hayvanlar">
            {s.animalTags.length === 0 ? '-' : s.animalTags.map((t) => <Tag key={t}>{t}</Tag>)}
          </Descriptions.Item>
          <Descriptions.Item label="İşlem açıklaması (çiftçiye görünür)" span={2}>
            {s.description}
          </Descriptions.Item>
          <Descriptions.Item label="İç not (çiftçi görmez)" span={2}>
            {d.internalNote ?? '-'}
          </Descriptions.Item>
          <Descriptions.Item label="Sonraki kontrol">
            {s.nextCheckDate
              ? `${formatDate(s.nextCheckDate)} · ${checkKindLabel(s.nextCheckKind)}`
              : '-'}
          </Descriptions.Item>
          <Descriptions.Item label="Düzeltme sayısı">{Number(s.revision)}</Descriptions.Item>
          <Descriptions.Item label="Hizmet">
            <Money value={s.serviceTotal} />
          </Descriptions.Item>
          <Descriptions.Item label="İlaç">
            <Money value={s.medicineTotal} />
          </Descriptions.Item>
          <Descriptions.Item label="Toplam">
            <strong>
              <Money value={s.total} />
            </strong>
          </Descriptions.Item>
          <Descriptions.Item label="Ödenen / Kalan">
            <Money value={s.paidAmount} /> / <Money value={s.outstanding} />
          </Descriptions.Item>
        </Descriptions>
      </Card>

      <Card title="Kalemler">
        <Table<VetLineDto>
          rowKey="id"
          size="small"
          pagination={false}
          dataSource={d.lines}
          columns={[
            { title: 'Kalem', dataIndex: 'name' },
            { title: 'Tür', render: (_, l) => itemKindLabel(l.kind) },
            {
              title: 'Miktar',
              align: 'right',
              render: (_, l) => `${formatQuantity(l.quantity)} ${unitLabel(l.unit)}`,
            },
            {
              title: 'Birim fiyat',
              align: 'right',
              render: (_, l) => formatUnitPrice(l.unitPrice),
            },
            { title: 'Tutar', align: 'right', render: (_, l) => <Money value={l.amount} /> },
          ]}
        />
      </Card>

      <Card title="Ödeme dağılımı">
        <Table<VetRecordPaymentRefDto>
          rowKey="paymentId"
          size="small"
          pagination={false}
          dataSource={d.payments}
          locale={{ emptyText: 'Bu işlem için ödeme alınmadı' }}
          columns={[
            { title: 'Tarih', render: (_, p) => formatDateTime(p.paidAt) },
            { title: 'Şekil', render: (_, p) => paymentMethodLabel(p.method) },
            {
              title: 'Bu işleme dağıtılan',
              align: 'right',
              render: (_, p) => <Money value={p.amount} />,
            },
            {
              title: 'Durum',
              render: (_, p) =>
                p.isCancelled ? <Tag>İptal edildi</Tag> : <Tag color="green">Geçerli</Tag>,
            },
            {
              title: '',
              render: (_, p) =>
                canPay && !p.isCancelled ? (
                  <Button size="small" danger onClick={() => setCancelPayment(p)}>
                    Ödemeyi iptal et
                  </Button>
                ) : null,
            },
          ]}
        />
      </Card>

      <Card title="Düzeltme geçmişi">
        <Table<VetRevisionDto>
          rowKey={(r) => String(r.revision)}
          size="small"
          pagination={false}
          dataSource={d.revisions}
          locale={{ emptyText: 'Bu işlem düzeltilmedi' }}
          columns={[
            { title: 'No', render: (_, r) => Number(r.revision) },
            { title: 'Tarih', render: (_, r) => formatDateTime(r.changedAt) },
            { title: 'Düzelten', dataIndex: 'changedByName' },
            {
              title: 'Toplam',
              render: (_, r) => (
                <span>
                  <Money value={r.oldTotal} /> → <Money value={r.newTotal} />
                </span>
              ),
            },
            { title: 'Gerekçe', dataIndex: 'reason' },
          ]}
        />
      </Card>

      <ReasonModal
        open={cancelOpen}
        title="İşlemi iptal et"
        okText="İşlemi iptal et"
        danger
        onClose={() => setCancelOpen(false)}
        info={
          <Space orientation="vertical">
            <Typography.Text>
              İptal edilen işlem silinmez; iptal gerekçesiyle birlikte saklanır, çiftçi dökümünde ve
              gelir hesabında görünmez.
            </Typography.Text>
            <Alert
              type={hasActivePayments ? 'warning' : 'info'}
              showIcon
              title="Ödemesi olan işlem iptal edilemez. Önce işleme dağıtılmış ödemeyi (Ödeme dağılımı bölümünden) iptal etmeniz gerekir."
            />
          </Space>
        }
        onSubmit={async (reason) => {
          await cancelRecord.mutateAsync({ id: s.id, data: { reason } });
          await invalidateByPrefix(client, '/api/vet');
          void message.success('İşlem iptal edildi.');
        }}
      />
      <ReasonModal
        open={cancelPayment !== null}
        title="Ödemeyi iptal et"
        okText="Ödemeyi iptal et"
        danger
        onClose={() => setCancelPayment(null)}
        info={
          <Alert
            type="warning"
            showIcon
            title="Ödeme tek parça iptal edilir; dağıtıldığı tüm işlemlerin ödenen tutarı geri düşer."
          />
        }
        onSubmit={async (reason) => {
          if (!cancelPayment) return;
          await cancelPay.mutateAsync({ id: cancelPayment.paymentId, data: { reason } });
          await invalidateByPrefix(client, '/api/vet');
          void message.success('Ödeme iptal edildi.');
        }}
      />
      {correctOpen && <CorrectRecordModal detail={d} open onClose={() => setCorrectOpen(false)} />}
    </Space>
  );
}
