import { Alert, Card, DatePicker, Space, Statistic, Table, Tag } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { ApiError } from '../../api/errors';
import { useGetHouseholdMilkReport } from '../../api/generated/endpoints/süt-takip/süt-takip';
import type { MilkDayDto } from '../../api/generated/model';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatQuantity } from '../../lib/format';
import { addDays } from '../../lib/milkDates';
import { turkeyToday } from '../../lib/turkeyTime';

function KgCell({
  kg,
  recordId,
  corrected,
}: {
  kg: number | string | null;
  recordId: string | null;
  corrected: boolean;
}) {
  if (kg === null) return <span style={{ color: '#bfbfbf' }}>-</span>;
  const text = `${formatQuantity(kg)} kg`;
  return (
    <Space size={4}>
      {recordId ? <Link to={`/sut/kayitlar/${recordId}`}>{text}</Link> : text}
      {corrected && <Tag color="orange">Düzeltildi</Tag>}
    </Space>
  );
}

/** Hane süt raporu: tarih aralığı, günlük sabah/akşam kg, toplamlar (sunucudan) ve — yalnızca sunucu gönderiyorsa — tutar. */
export function HouseholdMilkReport({ householdId }: { householdId: string }) {
  const [range, setRange] = useState<[string, string]>(() => {
    const today = turkeyToday();
    return [addDays(today, -30), today];
  });
  const { data, isPending, error } = useGetHouseholdMilkReport(householdId, {
    from: range[0],
    to: range[1],
  });

  if (error instanceof ApiError && (error.status === 404 || error.status === 403)) {
    return (
      <Alert
        type="warning"
        showIcon
        title="Hane bulunamadı ya da erişim yetkiniz yok"
        description="Bu hanenin süt kayıtlarını görüntüleme yetkiniz yok ya da hane mevcut değil."
      />
    );
  }

  const report = data?.data;
  const withAmounts = report?.includesAmounts === true;

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Space wrap>
        <span>Tarih aralığı:</span>
        <DatePicker.RangePicker
          allowClear={false}
          format="DD.MM.YYYY"
          value={[dayjs(range[0]), dayjs(range[1])]}
          disabledDate={(d: Dayjs) => d.format('YYYY-MM-DD') > turkeyToday()}
          onChange={(v) => {
            if (v?.[0] && v[1]) setRange([v[0].format('YYYY-MM-DD'), v[1].format('YYYY-MM-DD')]);
          }}
        />
        <span style={{ color: '#8c8c8c', fontSize: 12 }}>En çok 366 gün</span>
      </Space>
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      <Card size="small" loading={isPending}>
        {report && (
          <Space size="large" wrap>
            <Statistic title="Toplam süt" value={`${formatQuantity(report.totalKg)} kg`} />
            <Statistic title="Kayıt sayısı" value={formatQuantity(report.recordCount)} />
            {withAmounts && (
              <Statistic
                title="Süt alacağı"
                valueRender={() => <Money value={report.totalAmount} />}
                value={0}
              />
            )}
          </Space>
        )}
      </Card>
      <Table<MilkDayDto>
        rowKey="date"
        size="small"
        loading={isPending}
        pagination={{ pageSize: 31, showSizeChanger: false, hideOnSinglePage: true }}
        dataSource={report ? [...report.days].reverse() : []}
        locale={{ emptyText: 'Bu aralıkta süt kaydı yok' }}
        columns={[
          { title: 'Tarih', dataIndex: 'date', render: formatDate, width: 110 },
          {
            title: 'Sabah',
            render: (_, d) => (
              <KgCell
                kg={d.morningKg}
                recordId={d.morningRecordId}
                corrected={d.morningCorrected}
              />
            ),
          },
          {
            title: 'Akşam',
            render: (_, d) => (
              <KgCell
                kg={d.eveningKg}
                recordId={d.eveningRecordId}
                corrected={d.eveningCorrected}
              />
            ),
          },
          {
            title: 'Gün toplamı',
            align: 'right',
            render: (_, d) => <strong>{formatQuantity(d.totalKg)} kg</strong>,
          },
          ...(withAmounts
            ? [
                {
                  title: 'Tutar',
                  align: 'right' as const,
                  render: (_: unknown, d: MilkDayDto) =>
                    d.amount !== null ? <Money value={d.amount} /> : '-',
                },
              ]
            : []),
        ]}
      />
    </Space>
  );
}
