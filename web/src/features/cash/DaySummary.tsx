import { Descriptions, Table, Tag } from 'antd';
import type { CashDayDto, CashMovementDto } from '../../api/generated/model';
import { Money, SignedMoney } from '../../components/Money';
import { formatDate, formatDateTime } from '../../lib/format';
import { DIFFERENCE_LABEL, differenceKind } from './cashMath';
import { MovementTypeTag } from './labels';

export function DifferenceText({ value }: { value: number | string | null | undefined }) {
  if (value === null || value === undefined) return <span>-</span>;
  const kind = differenceKind(value);
  return (
    <span>
      <Tag color={kind === 'none' ? 'green' : kind === 'short' ? 'red' : 'orange'}>
        {DIFFERENCE_LABEL[kind]}
      </Tag>{' '}
      <SignedMoney value={value} />
    </span>
  );
}

/** Kasa günü özeti (açılış farkı, avans ödemeleri, geri almalar, elle hareketler, kapanış farkı). */
export function DaySummary({ day }: { day: CashDayDto }) {
  return (
    <Descriptions column={{ xs: 1, md: 2 }} size="small" bordered>
      <Descriptions.Item label="Gün">{formatDate(day.businessDate)}</Descriptions.Item>
      <Descriptions.Item label="Durum">
        <Tag color={day.status === 'Open' ? 'green' : 'default'}>
          {day.status === 'Open' ? 'Açık' : 'Kapalı'}
        </Tag>
      </Descriptions.Item>
      <Descriptions.Item label="Açılış sayımı">
        <Money value={day.openingAmount} /> · {day.openedByName ?? '-'} ·{' '}
        {formatDateTime(day.openedAt)}
        {day.openingNote && <div>{day.openingNote}</div>}
      </Descriptions.Item>
      <Descriptions.Item label="Açılış farkı (önceki kapanışa göre)">
        {day.previousClosingAmount === null ? (
          'İlk gün; önceki kapanış yok'
        ) : (
          <>
            Önceki kapanış: <Money value={day.previousClosingAmount} /> ·{' '}
            <DifferenceText value={day.openingDifference} />
          </>
        )}
      </Descriptions.Item>
      <Descriptions.Item label="Avans ödemeleri (çıkış)">
        <Money value={day.advancePayoutsTotal} />
      </Descriptions.Item>
      <Descriptions.Item label="Avans ödemesi geri almaları (giriş)">
        <Money value={day.advanceReversalsTotal} />
      </Descriptions.Item>
      <Descriptions.Item label="Elle giriş">
        <Money value={day.manualInTotal} />
      </Descriptions.Item>
      <Descriptions.Item label="Elle çıkış">
        <Money value={day.manualOutTotal} />
      </Descriptions.Item>
      <Descriptions.Item label="Beklenen nakit">
        <strong>
          <Money value={day.expectedAmount} />
        </strong>
      </Descriptions.Item>
      <Descriptions.Item label="Kapanış sayımı">
        {day.status === 'Closed' ? (
          <>
            <Money value={day.countedAmount} /> · {day.closedByName ?? '-'} ·{' '}
            {formatDateTime(day.closedAt)}
            {day.closingNote && <div>{day.closingNote}</div>}
          </>
        ) : (
          'Gün henüz kapanmadı'
        )}
      </Descriptions.Item>
      {day.status === 'Closed' && (
        <Descriptions.Item label="Kapanış farkı (sayılan - beklenen)">
          <DifferenceText value={day.difference} />
        </Descriptions.Item>
      )}
    </Descriptions>
  );
}

export function MovementsTable({ movements }: { movements: CashMovementDto[] }) {
  return (
    <Table<CashMovementDto>
      rowKey="id"
      size="small"
      pagination={false}
      dataSource={movements}
      locale={{ emptyText: 'Henüz hareket yok' }}
      scroll={{ x: 'max-content' }}
      columns={[
        { title: 'Saat', dataIndex: 'createdAt', render: formatDateTime },
        { title: 'Tür', render: (_, m) => <MovementTypeTag type={m.type} /> },
        {
          title: 'Açıklama / hane',
          render: (_, m) => (
            <span>
              {m.advanceHouseholdName
                ? `${m.advanceMemberNo ?? ''} · ${m.advanceHouseholdName}`
                : (m.description ?? '-')}
              {m.advanceHouseholdName && m.description && (
                <div style={{ color: '#8c8c8c' }}>{m.description}</div>
              )}
            </span>
          ),
        },
        {
          title: 'Tutar',
          align: 'right',
          render: (_, m) => (
            <SignedMoney value={m.direction === 'In' ? m.amount : -Number(m.amount)} />
          ),
        },
        {
          title: 'İşlemi yapan',
          dataIndex: 'createdByName',
          render: (v: string | null) => v ?? '-',
        },
      ]}
    />
  );
}
