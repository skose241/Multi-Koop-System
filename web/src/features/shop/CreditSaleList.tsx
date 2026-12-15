import { StopOutlined } from '@ant-design/icons';
import {
  App,
  Alert,
  Button,
  Card,
  DatePicker,
  Input,
  Space,
  Statistic,
  Switch,
  Table,
  Tag,
} from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import {
  useCancelCreditSale,
  useGetCreditSale,
  useListCreditSales,
} from '../../api/generated/endpoints/alışveriş/alışveriş';
import type { CreditSaleDto } from '../../api/generated/model';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatDateTime, toNumber } from '../../lib/format';
import { useDebounced } from '../../lib/useDebounced';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { HouseholdSearchSelect, type HouseholdChoice } from '../milk/HouseholdSearchSelect';
import { ReasonModal } from '../vet/ReasonModal';

const PAGE_SIZE = 20;

/** Veresiye satış listesi: tarih/hane süzgeci, iptal (yalnızca `canCancel` olan satırlarda). */
export function CreditSaleList() {
  const client = useQueryClient();
  const { message } = App.useApp();
  const [range, setRange] = useState<[string, string] | null>(null);
  const [household, setHousehold] = useState<HouseholdChoice | null>(null);
  const [searchText, setSearchText] = useState('');
  const search = useDebounced(searchText.trim());
  const [includeCancelled, setIncludeCancelled] = useState(false);
  const [page, setPage] = useState(1);
  const [cancelling, setCancelling] = useState<CreditSaleDto | null>(null);
  const cancel = useCancelCreditSale();
  const [params, setParams] = useSearchParams();
  const highlightId = params.get('satis');

  const list = useListCreditSales({
    page,
    pageSize: PAGE_SIZE,
    includeCancelled,
    ...(range ? { from: range[0], to: range[1] } : {}),
    ...(household ? { householdId: household.id } : {}),
    ...(search ? { search } : {}),
  });
  const data = list.data?.data;

  return (
    <Card title="Veresiye satışlar">
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <Space wrap>
          <DatePicker.RangePicker
            format="DD.MM.YYYY"
            aria-label="Tarih aralığı"
            onChange={(v) => {
              setRange(
                v && v[0] && v[1] ? [v[0].format('YYYY-MM-DD'), v[1].format('YYYY-MM-DD')] : null,
              );
              setPage(1);
            }}
          />
          <HouseholdSearchSelect
            value={household}
            onChange={(h) => {
              setHousehold(h);
              setPage(1);
            }}
            placeholder="Haneye göre süz"
            ariaLabel="Hane süzgeci"
          />
          <Input.Search
            allowClear
            placeholder="Fiş no ya da açıklama"
            aria-label="Fiş no ya da açıklama ara"
            style={{ width: 220 }}
            value={searchText}
            onChange={(e) => {
              setSearchText(e.target.value);
              setPage(1);
            }}
          />
          <Space size={4}>
            <Switch
              checked={includeCancelled}
              onChange={(v) => {
                setIncludeCancelled(v);
                setPage(1);
              }}
              aria-label="İptal edilenleri göster"
            />
            İptal edilenleri göster
          </Space>
        </Space>
        {highlightId && (
          <HighlightedSale
            id={highlightId}
            onClose={() => {
              params.delete('satis');
              setParams(params, { replace: true });
            }}
          />
        )}
        {list.error && <Alert type="error" showIcon title={describeError(list.error)} />}
        {data && (
          <Space size="large">
            <Statistic title="Geçerli satış sayısı" value={toNumber(data.activeCount)} />
            <Statistic
              title="Geçerli satış toplamı"
              valueRender={() => <Money value={data.activeTotal} />}
              value={0}
            />
          </Space>
        )}
        <Table<CreditSaleDto>
          rowKey="id"
          size="small"
          loading={list.isPending}
          dataSource={data?.page.items ?? []}
          locale={{ emptyText: 'Veresiye satış yok' }}
          scroll={{ x: 'max-content' }}
          pagination={{
            current: page,
            pageSize: PAGE_SIZE,
            total: toNumber(data?.page.totalCount),
            showSizeChanger: false,
            onChange: setPage,
          }}
          columns={[
            { title: 'Tarih', dataIndex: 'saleDate', render: formatDate },
            {
              title: 'Hane',
              render: (_, s) => `${s.memberNo} · ${s.householdName}`,
            },
            { title: 'Tutar', align: 'right', render: (_, s) => <Money value={s.amount} /> },
            { title: 'Fiş no', dataIndex: 'receiptNo', render: (v: string | null) => v ?? '-' },
            { title: 'Açıklama', dataIndex: 'description', render: (v: string | null) => v ?? '-' },
            {
              title: 'Giren',
              render: (_, s) => (
                <Space orientation="vertical" size={0}>
                  <span>{s.createdByName ?? '-'}</span>
                  <span style={{ color: '#8c8c8c' }}>{formatDateTime(s.createdAt)}</span>
                </Space>
              ),
            },
            {
              title: 'Durum',
              render: (_, s) =>
                s.isCancelled ? (
                  <Space orientation="vertical" size={0}>
                    <Tag color="default">İptal edildi</Tag>
                    <span style={{ color: '#8c8c8c' }}>
                      {s.cancelledByName ?? '-'} · {formatDateTime(s.cancelledAt)}
                    </span>
                    {s.cancelReason && <span style={{ color: '#8c8c8c' }}>{s.cancelReason}</span>}
                  </Space>
                ) : (
                  <Tag color="green">Geçerli</Tag>
                ),
            },
            {
              title: '',
              render: (_, s) =>
                s.canCancel ? (
                  <Button size="small" icon={<StopOutlined />} onClick={() => setCancelling(s)}>
                    İptal et
                  </Button>
                ) : null,
            },
          ]}
        />
      </Space>
      <ReasonModal
        open={cancelling !== null}
        title="Veresiye satışı iptal et"
        okText="Satışı iptal et"
        danger
        info={
          cancelling && (
            <Alert
              type="warning"
              showIcon
              title={`${cancelling.memberNo} · ${cancelling.householdName} · ${formatDate(cancelling.saleDate)} tarihli satışın cari hesap kaydı ters çevrilir. Kasiyer yalnızca kendi girdiği satışı aynı gün iptal edebilir; sonrasını muhasebe yapar.`}
            />
          )
        }
        onClose={() => setCancelling(null)}
        onSubmit={async (reason) => {
          if (!cancelling) return;
          await cancel.mutateAsync({ id: cancelling.id, data: { reason } });
          void message.success('Satış iptal edildi.');
          await Promise.all([
            invalidateByPrefix(client, '/api/shop'),
            invalidateByPrefix(client, '/api/ledger'),
            invalidateByPrefix(client, '/api/settlement'),
          ]);
        }}
      />
    </Card>
  );
}

/** "Mevcut satışı göster" bağlantısı: aynı fiş numaralı satış (receipt_no_exists). */
function HighlightedSale({ id, onClose }: { id: string; onClose: () => void }) {
  const query = useGetCreditSale(id);
  const sale = query.data?.data;
  return (
    <Alert
      type="info"
      showIcon
      closable
      onClose={onClose}
      title="Mevcut satış"
      description={
        query.error ? (
          describeError(query.error)
        ) : sale ? (
          <span>
            {sale.memberNo} · {sale.householdName} · <Money value={sale.amount} /> ·{' '}
            {formatDate(sale.saleDate)} · fiş {sale.receiptNo ?? '-'} · {sale.createdByName ?? '-'}
            {sale.isCancelled && ' · İptal edildi'}{' '}
          </span>
        ) : (
          'Yükleniyor...'
        )
      }
    />
  );
}
