import { PlusOutlined } from '@ant-design/icons';
import { Alert, Button, Card, Input, Select, Space, Table } from 'antd';
import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useListVetAnimals } from '../../api/generated/endpoints/veteriner/veteriner';
import type { AnimalDto, AnimalSpecies, AnimalStatus } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { toNumber } from '../../lib/format';
import { isProtectedOwner, ownerLabel } from './animalOwner';
import { AnimalFormModal } from './AnimalForms';
import { ANIMAL_STATUSES, AnimalStatusTag, SPECIES, sexLabel, speciesLabel } from './labels';

const PAGE_SIZE = 20;

export default function AnimalsPage() {
  const navigate = useNavigate();
  const [search, setSearch] = useState('');
  const [species, setSpecies] = useState<AnimalSpecies | undefined>();
  const [status, setStatus] = useState<AnimalStatus | undefined>();
  const [page, setPage] = useState(1);
  const [createOpen, setCreateOpen] = useState(false);
  const { data, isPending, error } = useListVetAnimals({
    page,
    pageSize: PAGE_SIZE,
    ...(search ? { search } : {}),
    ...(species ? { species } : {}),
    ...(status ? { status } : {}),
  });

  return (
    <Card
      title="Hayvanlar"
      extra={
        <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreateOpen(true)}>
          Yeni hayvan
        </Button>
      }
    >
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <Space wrap>
          <Input.Search
            allowClear
            placeholder="Küpe numarası ile ara"
            aria-label="Küpe numarası ara"
            style={{ width: 260 }}
            onSearch={(v) => {
              setSearch(v.trim());
              setPage(1);
            }}
          />
          <Select
            allowClear
            style={{ width: 130 }}
            placeholder="Tür"
            aria-label="Tür"
            options={SPECIES}
            value={species}
            onChange={(v) => {
              setSpecies(v);
              setPage(1);
            }}
          />
          <Select
            allowClear
            style={{ width: 130 }}
            placeholder="Durum"
            aria-label="Durum"
            options={ANIMAL_STATUSES}
            value={status}
            onChange={(v) => {
              setStatus(v);
              setPage(1);
            }}
          />
        </Space>
        <Alert
          type="info"
          showIcon
          title="Üye hanelerinin hayvanları tüm veterinerler için ortaktır. Üye dışı müşterinin hayvanını yalnızca müşteriyi kaydeden veteriner düzenleyebilir."
        />
        {error && <Alert type="error" showIcon title={describeError(error)} />}
        <Table<AnimalDto>
          rowKey="id"
          loading={isPending}
          dataSource={data?.data.items ?? []}
          locale={{ emptyText: 'Hayvan bulunamadı' }}
          scroll={{ x: 'max-content' }}
          pagination={{
            current: page,
            pageSize: PAGE_SIZE,
            total: toNumber(data?.data.totalCount),
            showSizeChanger: false,
            onChange: setPage,
          }}
          columns={[
            {
              title: 'Küpe no',
              render: (_, a) => <Link to={`/veteriner/hayvanlar/${a.id}`}>{a.earTag}</Link>,
            },
            { title: 'Ad', dataIndex: 'name' },
            { title: 'Tür', render: (_, a) => speciesLabel(a.species) },
            { title: 'Cinsiyet', render: (_, a) => sexLabel(a.sex) },
            {
              title: 'Sahip',
              render: (_, a) => (
                <span>
                  {ownerLabel(a.owner)}
                  {isProtectedOwner(a.owner) && (
                    <span style={{ color: '#8c8c8c' }}> (salt okunur)</span>
                  )}
                </span>
              ),
            },
            { title: 'Durum', render: (_, a) => <AnimalStatusTag status={a.status} /> },
          ]}
        />
      </Space>
      <AnimalFormModal
        open={createOpen}
        animal={null}
        onClose={() => setCreateOpen(false)}
        onSaved={(a) => {
          if (a?.id) void navigate(`/veteriner/hayvanlar/${a.id}`);
        }}
      />
    </Card>
  );
}
