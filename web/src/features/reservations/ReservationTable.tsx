import { Space, Table, Tag, Typography } from 'antd';
import type { TablePaginationConfig } from 'antd';
import { Link } from 'react-router-dom';
import type { ReservationDto, ReservationResourceDto } from '../../api/generated/model';
import { formatDateTime, formatMoney, formatQuantity } from '../../lib/format';
import {
  KIND_LABEL,
  POOL_STATUS_LABEL,
  ReservationFlags,
  StatusTag,
  exceededLimitNames,
} from './labels';
import { ReservationActions } from './ReservationActions';
import { formatRange } from './time';

/** Rezervasyon listesi satırı: kaynak, hane + üye no, tarih-saat, durum, talebi açan ve işaretler. İşlem düğmeleri DTO bayraklarına göre. */
export function ReservationTable({
  items,
  loading,
  pagination,
  resources,
  emptyText = 'Rezervasyon yok',
  withActions = true,
}: {
  items: ReservationDto[];
  loading?: boolean;
  pagination?: TablePaginationConfig | false;
  resources?: ReservationResourceDto[];
  emptyText?: string;
  withActions?: boolean;
}) {
  const byId = new Map((resources ?? []).map((x) => [x.id, x]));
  return (
    <Table<ReservationDto>
      rowKey="id"
      size="small"
      loading={loading}
      dataSource={items}
      locale={{ emptyText }}
      scroll={{ x: 'max-content' }}
      pagination={pagination ?? false}
      columns={[
        {
          title: 'Kaynak',
          render: (_, r) => {
            const pool = byId.get(r.resourceId)?.poolWaterStatus;
            return (
              <Space orientation="vertical" size={0}>
                <span>{r.resourceName}</span>
                <span style={{ color: '#8c8c8c' }}>{KIND_LABEL[r.kind]}</span>
                {pool && pool !== 'Sufficient' && (
                  <Tag color={pool === 'None' ? 'red' : 'orange'}>
                    {`Havuzda su: ${POOL_STATUS_LABEL[pool]}`}
                  </Tag>
                )}
              </Space>
            );
          },
        },
        { title: 'Hane', render: (_, r) => `${r.memberNo} · ${r.householdName}` },
        {
          title: 'Tarih ve saat',
          render: (_, r) => (
            <Space orientation="vertical" size={0}>
              <span>{formatRange(r.startAt, r.endAt)}</span>
              {r.timeChanged && (
                <span style={{ color: '#8c8c8c' }}>
                  İstenen: {formatRange(r.requestedStartAt, r.requestedEndAt)}
                </span>
              )}
              {r.requestedResourceName && (
                <span style={{ color: '#8c8c8c' }}>İstenen kaynak: {r.requestedResourceName}</span>
              )}
            </Space>
          ),
        },
        {
          title: 'Durum',
          render: (_, r) => (
            <Space orientation="vertical" size={0}>
              <StatusTag reservation={r} />
              {r.operatorName && (
                <span style={{ color: '#8c8c8c' }}>Operatör: {r.operatorName}</span>
              )}
              {r.status === 'Completed' && r.actualHours !== null && (
                <span style={{ color: '#8c8c8c' }}>
                  {formatQuantity(r.actualHours)} saat · {formatMoney(r.chargeAmount)}
                </span>
              )}
            </Space>
          ),
        },
        {
          title: 'Talebi açan',
          render: (_, r) => (
            <Space orientation="vertical" size={0}>
              <span>{r.requestedByName ?? '-'}</span>
              <span style={{ color: '#8c8c8c' }}>{formatDateTime(r.requestedAt)}</span>
            </Space>
          ),
        },
        {
          title: 'İşaretler',
          render: (_, r) => (
            <Space orientation="vertical" size={2}>
              <ReservationFlags reservation={r} />
              {r.exceededLimit && (
                <Typography.Text type="secondary" style={{ maxWidth: 260 }}>
                  {`Aşılan: ${exceededLimitNames(r).join(', ') || 'sınır'}`}
                  {r.exceedReason ? ` · Gerekçe: ${r.exceedReason}` : ''}
                </Typography.Text>
              )}
            </Space>
          ),
        },
        {
          title: '',
          render: (_, r) => (
            <Space orientation="vertical" size={4}>
              {withActions && <ReservationActions reservation={r} />}
              <Link to={`/rezervasyonlar/${r.id}`}>Ayrıntı</Link>
            </Space>
          ),
        },
      ]}
    />
  );
}
