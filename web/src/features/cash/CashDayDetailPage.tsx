import { Alert, Card, Space } from 'antd';
import { Link, useParams } from 'react-router-dom';
import { useGetCashDay } from '../../api/generated/endpoints/kasa/kasa';
import { describeError } from '../../lib/errorMessages';
import { formatDate } from '../../lib/format';
import { DaySummary, MovementsTable } from './DaySummary';

/** Kasa günü ayrıntısı: özet (açılış farkı, ödemeler, geri almalar, elle hareketler, kapanış farkı) ve hareketler. */
export default function CashDayDetailPage() {
  const { id = '' } = useParams();
  const query = useGetCashDay(id);
  if (query.error) {
    return (
      <Alert
        type="error"
        showIcon
        title={describeError(query.error)}
        action={<Link to="/kasa/raporlar">Listeye dön</Link>}
      />
    );
  }
  const detail = query.data?.data;
  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Card
        loading={query.isPending}
        title={detail ? `Kasa günü · ${formatDate(detail.day.businessDate)}` : 'Kasa günü'}
        extra={<Link to="/kasa/raporlar">Listeye dön</Link>}
      >
        {detail && <DaySummary day={detail.day} />}
      </Card>
      {detail && (
        <Card title="Hareketler">
          <MovementsTable movements={detail.movements} />
        </Card>
      )}
    </Space>
  );
}
