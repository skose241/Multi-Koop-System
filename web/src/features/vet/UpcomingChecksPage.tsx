import { Alert, Card, DatePicker, Space, Table, Tag } from 'antd';
import dayjs from 'dayjs';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useListVetUpcomingChecks } from '../../api/generated/endpoints/veteriner/veteriner';
import type { VetUpcomingCheckDto } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { formatDate } from '../../lib/format';
import { checkKindLabel } from './labels';
import { PartyLabel } from './PartyLabel';

/** Yaklaşan kontroller (veterinerin kendi işlemleri; varsayılan bugünden 30 gün). */
export default function UpcomingChecksPage() {
  const [range, setRange] = useState<[string, string] | null>(null);
  const { data, isPending, error } = useListVetUpcomingChecks(
    range ? { from: range[0], to: range[1] } : {},
  );
  return (
    <Card title="Yaklaşan kontroller">
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <DatePicker.RangePicker
          format="DD.MM.YYYY"
          aria-label="Tarih aralığı"
          value={range ? [dayjs(range[0]), dayjs(range[1])] : null}
          onChange={(v) =>
            setRange(v?.[0] && v[1] ? [v[0].format('YYYY-MM-DD'), v[1].format('YYYY-MM-DD')] : null)
          }
        />
        <Alert
          type="info"
          showIcon
          title="Aralık seçilmezse bugünden itibaren 30 gün gösterilir. Süresi geçmiş kontroller, seçtiğiniz aralık geçmişi kapsıyorsa işaretli gelir."
        />
        {error && <Alert type="error" showIcon title={describeError(error)} />}
        <Table<VetUpcomingCheckDto>
          rowKey="recordId"
          loading={isPending}
          dataSource={data?.data ?? []}
          pagination={false}
          locale={{ emptyText: 'Yaklaşan kontrol yok' }}
          scroll={{ x: 'max-content' }}
          columns={[
            {
              title: 'Tarih',
              render: (_, c) => (
                <span>
                  {formatDate(c.checkDate)} {c.isOverdue && <Tag color="red">Gecikmiş</Tag>}
                </span>
              ),
            },
            { title: 'Tür', render: (_, c) => checkKindLabel(c.checkKind) },
            { title: 'Müşteri', render: (_, c) => <PartyLabel party={c.customer} /> },
            {
              title: 'Hayvanlar',
              render: (_, c) => c.animalTags.map((t) => <Tag key={t}>{t}</Tag>),
            },
            { title: 'İşlem', dataIndex: 'description', ellipsis: true, width: 260 },
            {
              title: '',
              render: (_, c) => <Link to={`/veteriner/islemler/${c.recordId}`}>İşleme git</Link>,
            },
          ]}
        />
      </Space>
    </Card>
  );
}
