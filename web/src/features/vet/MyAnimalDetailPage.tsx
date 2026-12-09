import { Alert, Card, Descriptions, Skeleton, Space, Table, Tag } from 'antd';
import { Link, useParams } from 'react-router-dom';
import { useGetMyAnimal } from '../../api/generated/endpoints/veteriner/veteriner';
import type { MyAnimalPastRecordDto } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatDateTime, formatQuantity } from '../../lib/format';
import { AnimalStatusTag, sexLabel, speciesLabel, unitLabel } from './labels';
import { MyRecordsTable } from './MyRecordsTable';

export default function MyAnimalDetailPage() {
  const { id = '' } = useParams();
  const { data, isPending, error } = useGetMyAnimal(id);
  if (isPending) return <Skeleton active />;
  if (error || !data) return <Alert type="error" showIcon title={describeError(error)} />;
  const { animal, records, previousHistory } = data.data;

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Card
        title={
          <span>
            {animal.earTag} <AnimalStatusTag status={animal.status} />
          </span>
        }
        extra={<Link to="/hayvanlarim">Hayvanlarım</Link>}
      >
        <Descriptions column={{ xs: 1, md: 2 }} bordered size="small">
          <Descriptions.Item label="Küpe numarası">{animal.earTag}</Descriptions.Item>
          <Descriptions.Item label="Ad">{animal.name ?? '-'}</Descriptions.Item>
          <Descriptions.Item label="Tür">{speciesLabel(animal.species)}</Descriptions.Item>
          <Descriptions.Item label="Irk">{animal.breed ?? '-'}</Descriptions.Item>
          <Descriptions.Item label="Cinsiyet">{sexLabel(animal.sex)}</Descriptions.Item>
          <Descriptions.Item label="Doğum tarihi">{formatDate(animal.birthDate)}</Descriptions.Item>
        </Descriptions>
      </Card>

      <Card title="İşlem geçmişi">
        <MyRecordsTable records={records} showAnimals={false} />
      </Card>

      {previousHistory.length > 0 && (
        <Card title="Önceki sahiplik dönemi">
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 12 }}
            title="Bu hayvan size geçmeden önce yapılan tedaviler. Tutar ve ödeme bilgisi gösterilmez."
          />
          <Table<MyAnimalPastRecordDto>
            rowKey={(r, i) => `${i}-${r.performedAt}`}
            size="small"
            pagination={false}
            dataSource={previousHistory}
            columns={[
              {
                title: 'Tarih',
                render: (_, r) => (
                  <span>
                    {formatDateTime(r.performedAt)} <Tag>Önceki sahiplik dönemi</Tag>
                  </span>
                ),
              },
              { title: 'İşlem', render: (_, r) => r.description ?? '-' },
              {
                title: 'İlaçlar',
                render: (_, r) =>
                  r.medicines.length === 0
                    ? '-'
                    : r.medicines
                        .map(
                          (m) => `${m.name} (${formatQuantity(m.quantity)} ${unitLabel(m.unit)})`,
                        )
                        .join(', '),
              },
            ]}
          />
        </Card>
      )}
    </Space>
  );
}
