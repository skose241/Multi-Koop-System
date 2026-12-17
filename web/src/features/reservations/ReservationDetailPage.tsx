import { Alert, Card, Descriptions, Space, Table } from 'antd';
import { Link, useParams } from 'react-router-dom';
import { useGetReservation } from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import type { ReservationCorrectionDto, ReservationDto } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { formatDateTime, formatMoney, formatQuantity, formatUnitPrice } from '../../lib/format';
import {
  KIND_LABEL,
  ReservationFlags,
  STATUS_LABEL,
  StatusTag,
  exceededLimitNames,
} from './labels';
import { ReservationActions } from './ReservationActions';
import { formatRange } from './time';

function usageText(
  start: string | null,
  hours: number | string | null,
  amount: number | string | null,
) {
  if (!start || hours === null) return '-';
  return `${formatDateTime(start)} · ${formatQuantity(hours)} saat · ${formatMoney(amount)}`;
}

export default function ReservationDetailPage() {
  const { id = '' } = useParams();
  const query = useGetReservation(id);
  if (query.error) {
    return (
      <Alert type="error" showIcon title={describeError(query.error, 'Rezervasyon yüklenemedi.')} />
    );
  }
  const detail = query.data?.data;
  if (!detail) return <Card loading />;
  const r: ReservationDto = detail.reservation;
  const corrections = detail.corrections ?? [];

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Link to="/rezervasyonlar">← Rezervasyon listesi</Link>
      <Card
        title={`${r.resourceName} · ${formatRange(r.startAt, r.endAt)}`}
        extra={<ReservationActions reservation={r} size="middle" />}
      >
        {r.lateEntered && (
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            title="Geç girilen kullanım"
            description="Kullanım günü kapanmış bir döneme düştüğü için borç şimdiki açık döneme yazıldı; gerçek kullanım tarihi ve o günün saat ücreti korundu."
          />
        )}
        {r.isExpiredNow && r.status === 'Pending' && (
          <Alert
            type="warning"
            showIcon
            style={{ marginBottom: 16 }}
            title="Talep başlama saatine kadar onaylanmadığı için süresi düştü; saati tutmaz ve onaylanamaz."
          />
        )}
        <Descriptions bordered size="small" column={{ xs: 1, md: 2 }}>
          <Descriptions.Item label="Durum">
            <Space wrap>
              <StatusTag reservation={r} />
              <ReservationFlags reservation={r} />
            </Space>
          </Descriptions.Item>
          <Descriptions.Item label="Tür">{KIND_LABEL[r.kind]}</Descriptions.Item>
          <Descriptions.Item label="Hane">{`${r.memberNo} · ${r.householdName}`}</Descriptions.Item>
          <Descriptions.Item label="Kaynak">
            {r.resourceName}
            {r.poolName ? ` (havuz: ${r.poolName})` : ''}
          </Descriptions.Item>
          <Descriptions.Item label="Rezervasyon">
            {formatRange(r.startAt, r.endAt)}
          </Descriptions.Item>
          <Descriptions.Item label="Süre">{`${formatQuantity(r.hours)} saat`}</Descriptions.Item>
          {(r.timeChanged || r.requestedResourceName) && (
            <Descriptions.Item label="İlk istenen" span={2}>
              {`${r.requestedResourceName ?? r.resourceName} · ${formatRange(r.requestedStartAt, r.requestedEndAt)}`}
            </Descriptions.Item>
          )}
          <Descriptions.Item label="Talebi açan">
            {`${r.requestedByName ?? '-'}${r.requestedOnBehalf ? ' (çiftçi adına)' : ''} · ${formatDateTime(r.requestedAt)}`}
          </Descriptions.Item>
          <Descriptions.Item label="Talep notu">{r.note ?? '-'}</Descriptions.Item>
          {r.decidedByName && (
            <Descriptions.Item label="Karar">
              {`${r.decidedByName} · ${formatDateTime(r.decidedAt)}${r.decisionNote ? ` · ${r.decisionNote}` : ''}`}
            </Descriptions.Item>
          )}
          {r.operatorName && (
            <Descriptions.Item label="Operatör">{r.operatorName}</Descriptions.Item>
          )}
          {r.exceededLimit && (
            <Descriptions.Item label="Sınır aşıldı" span={2}>
              {`${exceededLimitNames(r).join(', ') || 'Evet'} · Gerekçe: ${r.exceedReason ?? '-'}${r.exceededByName ? ` (${r.exceededByName})` : ''}${r.exceededForSelf ? ' · kendi hanesi için' : ''}`}
            </Descriptions.Item>
          )}
          {r.status === 'Expired' && (
            <Descriptions.Item label="Süresi düştü">
              {formatDateTime(r.expiredAt)}
            </Descriptions.Item>
          )}
          {r.cancelledAt && (
            <Descriptions.Item label="İptal" span={2}>
              {`${r.cancelledByName ?? '-'} · ${formatDateTime(r.cancelledAt)}${r.cancelReason ? ` · ${r.cancelReason}` : ''}`}
            </Descriptions.Item>
          )}
          {r.notUsedAt && (
            <Descriptions.Item label="Kullanılmadı" span={2}>
              {`${r.completedAt ? 'Girilen kullanım geri alındı, borç yok · ' : 'Borç yazılmadı · '}${r.notUsedByName ?? '-'} · ${formatDateTime(r.notUsedAt)}${r.notUsedReason ? ` · ${r.notUsedReason}` : ''}`}
            </Descriptions.Item>
          )}
          {r.status === 'Completed' && (
            <>
              <Descriptions.Item label="Gerçek kullanım" span={2}>
                {usageText(r.actualStartAt, r.actualHours, r.chargeAmount)}
              </Descriptions.Item>
              <Descriptions.Item label="Saat ücreti (kullanım günü)">
                {formatUnitPrice(r.unitPrice)}
              </Descriptions.Item>
              <Descriptions.Item label="Giren">
                {`${r.completedByName ?? '-'} · ${formatDateTime(r.completedAt)}`}
              </Descriptions.Item>
            </>
          )}
        </Descriptions>
      </Card>
      {corrections.length > 0 && (
        <Card title="Düzeltme geçmişi">
          <Table<ReservationCorrectionDto>
            rowKey="revision"
            size="small"
            pagination={false}
            scroll={{ x: 'max-content' }}
            dataSource={corrections}
            columns={[
              { title: 'Sıra', render: (_, c) => String(c.revision) },
              { title: 'Tarih', render: (_, c) => formatDateTime(c.correctedAt) },
              {
                title: 'Eski',
                render: (_, c) =>
                  c.oldActualStartAt
                    ? usageText(c.oldActualStartAt, c.oldActualHours, c.oldChargeAmount)
                    : STATUS_LABEL[c.oldStatus],
              },
              {
                title: 'Yeni',
                render: (_, c) =>
                  c.newActualStartAt
                    ? usageText(c.newActualStartAt, c.newActualHours, c.newChargeAmount)
                    : STATUS_LABEL[c.newStatus],
              },
              { title: 'Gerekçe', dataIndex: 'reason' },
              { title: 'Düzelten', render: (_, c) => c.correctedByName ?? '-' },
            ]}
          />
        </Card>
      )}
    </Space>
  );
}
