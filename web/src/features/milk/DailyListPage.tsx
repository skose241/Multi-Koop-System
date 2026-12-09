import {
  Alert,
  Card,
  Checkbox,
  DatePicker,
  Input,
  Select,
  Space,
  Statistic,
  Table,
  Tag,
} from 'antd';
import dayjs from 'dayjs';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import {
  useListDailyMilk,
  useListMilkRouteOptions,
} from '../../api/generated/endpoints/süt-takip/süt-takip';
import type { DailyMilkItemDto, MilkSession } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { formatQuantity, toNumber } from '../../lib/format';
import { turkeyToday } from '../../lib/turkeyTime';
import { useDebounced } from '../../lib/useDebounced';
import { SESSIONS, sessionLabel, sourceLabel } from './labels';

const PAGE_SIZE = 25;

/** Günlük toplama listesi: tarih, sağım, güzergah süzgeçleri; toplamlar sunucudan gelir. */
export default function DailyListPage() {
  const [date, setDate] = useState(turkeyToday());
  const [session, setSession] = useState<MilkSession | undefined>(undefined);
  const [routeId, setRouteId] = useState<string | undefined>(undefined);
  const [offRouteOnly, setOffRouteOnly] = useState(false);
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const debouncedSearch = useDebounced(search.trim());

  const routes = useListMilkRouteOptions();

  const list = useListDailyMilk({
    date,
    page,
    pageSize: PAGE_SIZE,
    ...(session ? { session } : {}),
    ...(routeId ? { routeId } : {}),
    ...(offRouteOnly ? { offRouteOnly: true } : {}),
    ...(debouncedSearch ? { search: debouncedSearch } : {}),
  });
  const totals = list.data?.data.totals;
  const reset = () => setPage(1);

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Card title="Günlük toplama listesi">
        <Space wrap size="middle">
          <DatePicker
            allowClear={false}
            format="DD.MM.YYYY"
            value={dayjs(date)}
            disabledDate={(d) => d.format('YYYY-MM-DD') > turkeyToday()}
            onChange={(d) => {
              if (d) setDate(d.format('YYYY-MM-DD'));
              reset();
            }}
            aria-label="Tarih"
          />
          <Select
            allowClear
            placeholder="Tüm sağımlar"
            style={{ width: 150 }}
            value={session}
            options={SESSIONS}
            onChange={(v: MilkSession | undefined) => {
              setSession(v);
              reset();
            }}
            aria-label="Sağım"
          />
          {
            <Select
              allowClear
              placeholder="Tüm güzergahlar"
              style={{ width: 200 }}
              value={routeId}
              loading={routes.isPending}
              options={[...(routes.data?.data ?? [])]
                .sort((a, b) => Number(b.isActive) - Number(a.isActive))
                .map((r) => ({ value: r.id, label: r.isActive ? r.name : `${r.name} (pasif)` }))}
              onChange={(v: string | undefined) => {
                setRouteId(v);
                reset();
              }}
              aria-label="Güzergah"
            />
          }
          <Input.Search
            allowClear
            placeholder="Üye no ya da hane adı"
            style={{ width: 240 }}
            value={search}
            onChange={(e) => {
              setSearch(e.target.value);
              reset();
            }}
            aria-label="Ara"
          />
          <Checkbox
            checked={offRouteOnly}
            onChange={(e) => {
              setOffRouteOnly(e.target.checked);
              reset();
            }}
          >
            Yalnızca güzergah dışı
          </Checkbox>
        </Space>
      </Card>

      {list.error && <Alert type="error" showIcon title={describeError(list.error)} />}

      <Card size="small" loading={list.isPending}>
        {totals && (
          <Space size="large" wrap>
            <Statistic title="Hane sayısı" value={formatQuantity(totals.householdCount)} />
            <Statistic title="Kayıt sayısı" value={formatQuantity(totals.recordCount)} />
            <Statistic title="Toplam" value={`${formatQuantity(totals.totalKg)} kg`} />
            <Statistic title="Sabah" value={`${formatQuantity(totals.morningKg)} kg`} />
            <Statistic title="Akşam" value={`${formatQuantity(totals.eveningKg)} kg`} />
            <Statistic title="Güzergah dışı" value={formatQuantity(totals.offRouteCount)} />
            <Statistic title="Düzeltilmiş" value={formatQuantity(totals.correctedCount)} />
          </Space>
        )}
      </Card>

      <Table<DailyMilkItemDto>
        rowKey={(i) => i.record.id}
        size="small"
        loading={list.isPending}
        dataSource={list.data?.data.records.items ?? []}
        locale={{ emptyText: 'Bu süzgece uyan kayıt yok' }}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: toNumber(list.data?.data.records.totalCount),
          showSizeChanger: false,
          onChange: setPage,
        }}
        columns={[
          {
            title: 'Güzergah',
            render: (_, i) =>
              i.routeName
                ? `${i.routeName}${i.routeOrder ? ` · ${String(i.routeOrder)}` : ''}`
                : '-',
          },
          { title: 'Üye no', render: (_, i) => i.record.memberNo },
          { title: 'Hane', render: (_, i) => i.record.householdName },
          { title: 'Sağım', render: (_, i) => sessionLabel(i.record.session) },
          {
            title: 'Miktar',
            align: 'right',
            render: (_, i) => (
              <Space orientation="vertical" size={0} style={{ textAlign: 'right' }}>
                <strong>{formatQuantity(i.record.kg)} kg</strong>
                {i.record.correctedKg !== null && (
                  <span style={{ color: '#8c8c8c', fontSize: 12 }}>
                    okunan: {formatQuantity(i.record.readKg)} kg
                  </span>
                )}
              </Space>
            ),
          },
          {
            title: 'Durum',
            render: (_, i) => (
              <Space size={4} wrap>
                {i.record.isOffRoute && <Tag color="gold">Güzergah dışı</Tag>}
                {toNumber(i.record.revision) > 0 && <Tag color="orange">Düzeltildi</Tag>}
              </Space>
            ),
          },
          { title: 'Kaynak', render: (_, i) => sourceLabel(i.record.source) },
          { title: 'Giren', render: (_, i) => i.record.collectorName ?? '-' },
          {
            title: '',
            render: (_, i) => <Link to={`/sut/kayitlar/${i.record.id}`}>Ayrıntı</Link>,
          },
        ]}
      />
    </Space>
  );
}
