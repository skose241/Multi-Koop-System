import { Alert, Card, DatePicker, Select, Space, Table, Tabs, Tag } from 'antd';
import dayjs from 'dayjs';
import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import {
  useListMyAnimals,
  useListMyUpcomingChecks,
  useListMyVetRecords,
} from '../../api/generated/endpoints/veteriner/veteriner';
import type { AnimalDto, AnimalStatus, MyUpcomingCheckDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { describeError } from '../../lib/errorMessages';
import { formatDate, toNumber } from '../../lib/format';
import { ANIMAL_STATUSES, AnimalStatusTag, checkKindLabel, sexLabel, speciesLabel } from './labels';
import { MyRecordsTable } from './MyRecordsTable';

/** Çiftçi: Hayvanlarım, yaklaşan kontroller ve veteriner işlemlerim. İç not/ödeme yöntemi sunucudan gelmez. */
export default function MyAnimalsPage() {
  const { hasPermission } = useAuth();
  const [params, setParams] = useSearchParams();
  const tabs = [
    ...(hasPermission(P.VetAnimalsViewOwn)
      ? [{ key: 'hayvanlar', label: 'Hayvanlarım', children: <MyAnimalList /> }]
      : []),
    ...(hasPermission(P.VetRecordsViewOwn)
      ? [
          { key: 'kontroller', label: 'Yaklaşan kontroller', children: <MyUpcomingChecks /> },
          { key: 'islemler', label: 'Veteriner işlemlerim', children: <MyRecords /> },
        ]
      : []),
  ];
  const requested = params.get('sekme');
  const active = tabs.find((t) => t.key === requested)?.key ?? tabs[0]?.key;
  return (
    <Card title="Hayvanlarım">
      <Tabs
        activeKey={active}
        items={tabs}
        onChange={(key) => setParams({ sekme: key }, { replace: true })}
      />
    </Card>
  );
}

const PAGE_SIZE = 20;

function MyAnimalList() {
  const [status, setStatus] = useState<AnimalStatus | undefined>();
  const [page, setPage] = useState(1);
  const { data, isPending, error } = useListMyAnimals({
    page,
    pageSize: PAGE_SIZE,
    ...(status ? { status } : {}),
  });
  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Select
        allowClear
        style={{ width: 160 }}
        placeholder="Durum"
        aria-label="Durum"
        options={ANIMAL_STATUSES}
        value={status}
        onChange={(v) => {
          setStatus(v);
          setPage(1);
        }}
      />
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      <Table<AnimalDto>
        rowKey="id"
        loading={isPending}
        dataSource={data?.data.items ?? []}
        locale={{ emptyText: 'Kayıtlı hayvanınız yok' }}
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
            render: (_, a) => <Link to={`/hayvanlarim/${a.id}`}>{a.earTag}</Link>,
          },
          { title: 'Ad', dataIndex: 'name' },
          { title: 'Tür', render: (_, a) => speciesLabel(a.species) },
          { title: 'Cinsiyet', render: (_, a) => sexLabel(a.sex) },
          { title: 'Doğum', render: (_, a) => formatDate(a.birthDate) },
          { title: 'Durum', render: (_, a) => <AnimalStatusTag status={a.status} /> },
        ]}
      />
    </Space>
  );
}

function MyUpcomingChecks() {
  const [days, setDays] = useState(60);
  const { data, isPending, error } = useListMyUpcomingChecks({ days });
  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Select
        style={{ width: 200 }}
        aria-label="Kaç gün"
        value={days}
        options={[30, 60, 90, 180, 365].map((d) => ({ value: d, label: `Önümüzdeki ${d} gün` }))}
        onChange={setDays}
      />
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      <Table<MyUpcomingCheckDto>
        rowKey="recordId"
        loading={isPending}
        dataSource={data?.data ?? []}
        pagination={false}
        locale={{ emptyText: 'Yaklaşan kontrol yok' }}
        columns={[
          { title: 'Tarih', render: (_, c) => formatDate(c.checkDate) },
          { title: 'Tür', render: (_, c) => checkKindLabel(c.checkKind) },
          {
            title: 'Hayvanlar',
            render: (_, c) =>
              c.animals.length === 0 ? '-' : c.animals.map((a) => <Tag key={a.id}>{a.earTag}</Tag>),
          },
          { title: 'Veteriner', dataIndex: 'veterinarianName' },
        ]}
      />
    </Space>
  );
}

function MyRecords() {
  const [range, setRange] = useState<[string, string] | null>(null);
  const [page, setPage] = useState(1);
  const { data, isPending, error } = useListMyVetRecords({
    page,
    pageSize: PAGE_SIZE,
    ...(range ? { from: range[0], to: range[1] } : {}),
  });
  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <DatePicker.RangePicker
        format="DD.MM.YYYY"
        aria-label="Tarih aralığı"
        value={range ? [dayjs(range[0]), dayjs(range[1])] : null}
        onChange={(v) => {
          setRange(v?.[0] && v[1] ? [v[0].format('YYYY-MM-DD'), v[1].format('YYYY-MM-DD')] : null);
          setPage(1);
        }}
      />
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      <MyRecordsTable
        loading={isPending}
        records={data?.data.items ?? []}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: toNumber(data?.data.totalCount),
          showSizeChanger: false,
          onChange: setPage,
        }}
      />
    </Space>
  );
}
