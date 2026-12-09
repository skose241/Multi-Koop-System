import { Table, Tag } from 'antd';
import type { MyVetLineDto, MyVetRecordDto } from '../../api/generated/model';
import { Money } from '../../components/Money';
import { formatDate, formatDateTime, formatQuantity, formatUnitPrice } from '../../lib/format';
import { PaymentStatusTag, checkKindLabel, itemKindLabel, unitLabel } from './labels';

/**
 * Çiftçinin veteriner işlemleri: tarih, açıklama, ilaçlar, tutar, ödeme durumu.
 * Sunucu iç not ve ödeme yöntemini hiç göndermez; burada da gösterilmez.
 */
export function MyRecordsTable({
  records,
  loading,
  showAnimals = true,
  pagination,
}: {
  records: MyVetRecordDto[];
  loading?: boolean;
  showAnimals?: boolean;
  pagination?: React.ComponentProps<typeof Table>['pagination'];
}) {
  return (
    <Table<MyVetRecordDto>
      rowKey="id"
      size="small"
      loading={loading}
      dataSource={records}
      pagination={pagination ?? false}
      locale={{ emptyText: 'Veteriner işlemi yok' }}
      scroll={{ x: 'max-content' }}
      expandable={{
        expandedRowRender: (r) => (
          <Table<MyVetLineDto>
            rowKey={(l, i) => `${i}-${l.kind}-${l.name}`}
            size="small"
            pagination={false}
            dataSource={r.lines}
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
        ),
      }}
      columns={[
        { title: 'Tarih', render: (_, r) => formatDateTime(r.performedAt) },
        { title: 'Veteriner', dataIndex: 'veterinarianName' },
        ...(showAnimals
          ? [
              {
                title: 'Hayvanlar',
                render: (_: unknown, r: MyVetRecordDto) =>
                  r.animals.map((a) => <Tag key={a.id}>{a.earTag}</Tag>),
              },
            ]
          : []),
        { title: 'İşlem', dataIndex: 'description', width: 240 },
        {
          title: 'İlaçlar',
          render: (_, r) =>
            r.lines
              .filter((l) => l.kind === 'Medicine')
              .map((l) => `${l.name} (${formatQuantity(l.quantity)} ${unitLabel(l.unit)})`)
              .join(', ') || '-',
        },
        { title: 'Tutar', align: 'right', render: (_, r) => <Money value={r.total} /> },
        { title: 'Kalan', align: 'right', render: (_, r) => <Money value={r.outstanding} /> },
        { title: 'Ödeme', render: (_, r) => <PaymentStatusTag status={r.paymentStatus} /> },
        {
          title: 'Sonraki kontrol',
          render: (_, r) =>
            r.nextCheckDate
              ? `${formatDate(r.nextCheckDate)} · ${checkKindLabel(r.nextCheckKind)}`
              : '-',
        },
      ]}
    />
  );
}
