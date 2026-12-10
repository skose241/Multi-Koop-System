import { Alert, Button, Card, Descriptions, Skeleton, Space, Table, Tag } from 'antd';
import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import {
  useGetVetAnimal,
  useListVetRecords,
} from '../../api/generated/endpoints/veteriner/veteriner';
import type { AnimalOwnershipDto, VetRecordSummaryDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatDateTime } from '../../lib/format';
import { isProtectedOwner, ownerLabel } from './animalOwner';
import { AnimalFormModal, AnimalOwnerModal, AnimalStatusModal } from './AnimalForms';
import { AnimalStatusTag, PaymentStatusTag, sexLabel, speciesLabel } from './labels';

export default function AnimalDetailPage() {
  const { id = '' } = useParams();
  const { data, isPending, error } = useGetVetAnimal(id);
  const { hasPermission } = useAuth();
  const canSeeRecords = hasPermission(P.VetRecordsView);
  const records = useListVetRecords(
    { animalId: id, pageSize: 50 },
    { query: { enabled: canSeeRecords } },
  );
  const [editOpen, setEditOpen] = useState(false);
  const [statusOpen, setStatusOpen] = useState(false);
  const [ownerOpen, setOwnerOpen] = useState(false);

  if (isPending) return <Skeleton active />;
  if (error || !data) return <Alert type="error" showIcon title={describeError(error)} />;
  const { animal, ownershipHistory } = data.data;
  const readOnly = isProtectedOwner(animal.owner);

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Card
        title={
          <span>
            {animal.earTag} <AnimalStatusTag status={animal.status} />
          </span>
        }
        extra={
          !readOnly && (
            <Space wrap>
              <Button onClick={() => setEditOpen(true)}>Düzenle</Button>
              <Button onClick={() => setStatusOpen(true)}>Durum değiştir</Button>
              <Button onClick={() => setOwnerOpen(true)}>Sahip değiştir</Button>
            </Space>
          )
        }
      >
        {readOnly && (
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            title="Bu hayvan başka bir veterinerin üye dışı müşterisine ait; yalnızca görüntüleyebilirsiniz. Sahip bilgisi gösterilmez."
          />
        )}
        <Descriptions column={{ xs: 1, md: 2 }} bordered size="small">
          <Descriptions.Item label="Küpe numarası">{animal.earTag}</Descriptions.Item>
          <Descriptions.Item label="Ad">{animal.name ?? '-'}</Descriptions.Item>
          <Descriptions.Item label="Tür">{speciesLabel(animal.species)}</Descriptions.Item>
          <Descriptions.Item label="Irk">{animal.breed ?? '-'}</Descriptions.Item>
          <Descriptions.Item label="Cinsiyet">{sexLabel(animal.sex)}</Descriptions.Item>
          <Descriptions.Item label="Doğum tarihi">{formatDate(animal.birthDate)}</Descriptions.Item>
          <Descriptions.Item label="Sahip">{ownerLabel(animal.owner)}</Descriptions.Item>
          <Descriptions.Item label="Durum">
            {animal.statusDate ? `${formatDate(animal.statusDate)} tarihinde` : 'Aktif'}
          </Descriptions.Item>
          <Descriptions.Item label="Notlarım (yalnızca siz görürsünüz)" span={2}>
            {animal.notes ?? '-'}
          </Descriptions.Item>
        </Descriptions>
      </Card>

      <Card title="Sahiplik geçmişi">
        <Table<AnimalOwnershipDto>
          rowKey={(o, i) => `${i}-${o.validFrom}`}
          size="small"
          pagination={false}
          dataSource={ownershipHistory}
          columns={[
            { title: 'Sahip', render: (_, o) => ownerLabel(o.owner) },
            { title: 'Başlangıç', render: (_, o) => formatDateTime(o.validFrom) },
            {
              title: 'Bitiş',
              render: (_, o) =>
                o.validTo ? formatDateTime(o.validTo) : <Tag color="green">Şimdiki</Tag>,
            },
            { title: 'Kaydeden', dataIndex: 'changedByName' },
            { title: 'Not', dataIndex: 'note' },
          ]}
        />
      </Card>

      {canSeeRecords && (
        <Card title="İşlem geçmişi (yalnızca sizin işlemleriniz)">
          {records.error && <Alert type="error" showIcon title={describeError(records.error)} />}
          <Table<VetRecordSummaryDto>
            rowKey="id"
            size="small"
            loading={records.isPending}
            pagination={false}
            dataSource={records.data?.data.records.items ?? []}
            locale={{ emptyText: 'Bu hayvan için işleminiz yok' }}
            columns={[
              { title: 'Tarih', render: (_, r) => formatDateTime(r.performedAt) },
              { title: 'Açıklama', dataIndex: 'description', ellipsis: true },
              { title: 'Tutar', align: 'right', render: (_, r) => <Money value={r.total} /> },
              {
                title: 'Durum',
                render: (_, r) => <PaymentStatusTag status={r.paymentStatus} />,
              },
              {
                title: '',
                render: (_, r) => <Link to={`/veteriner/islemler/${r.id}`}>Ayrıntı</Link>,
              },
            ]}
          />
        </Card>
      )}

      {editOpen && <AnimalFormModal open animal={animal} onClose={() => setEditOpen(false)} />}
      <AnimalStatusModal animal={statusOpen ? animal : null} onClose={() => setStatusOpen(false)} />
      <AnimalOwnerModal animal={ownerOpen ? animal : null} onClose={() => setOwnerOpen(false)} />
    </Space>
  );
}
