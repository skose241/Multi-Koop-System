import { PlusOutlined } from '@ant-design/icons';
import { Alert, Button, Card, Skeleton, Space, Table, Tag, Typography } from 'antd';
import { lazy, Suspense, useState } from 'react';
import {
  useGetPriceHistory,
  useListPriceItems,
} from '../../api/generated/endpoints/fiyatlar/fiyatlar';
import type { PriceItemDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatUnitPrice } from '../../lib/format';
import { moduleLabel, unitLabel } from '../ledger/labels';
import { CreateItemModal, SetPriceModal, VoidVersionModal } from './PriceForms';
import { isVoided, toChartData, type PriceVersionRow } from './priceChartData';

// Grafik kütüphanesi ağırdır: yalnızca bu sayfada, geçmiş açılınca yüklenir.
const PriceChart = lazy(() => import('./PriceChart'));

export default function PricesPage() {
  const { hasPermission } = useAuth();
  const canManage = hasPermission(P.PricesManage);
  const items = useListPriceItems();
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [createOpen, setCreateOpen] = useState(false);
  const [priceFor, setPriceFor] = useState<PriceItemDto | null>(null);

  const selected = items.data?.data.find((i) => i.id === selectedId) ?? null;

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Card
        title="Fiyatlar"
        extra={
          canManage && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreateOpen(true)}>
              Yeni kalem
            </Button>
          )
        }
      >
        {items.error && (
          <Alert
            type="error"
            showIcon
            title={describeError(items.error)}
            style={{ marginBottom: 16 }}
          />
        )}
        <Table<PriceItemDto>
          rowKey="id"
          loading={items.isPending}
          dataSource={items.data?.data ?? []}
          pagination={false}
          locale={{ emptyText: 'Fiyat kalemi yok' }}
          columns={[
            { title: 'Kalem', dataIndex: 'name' },
            { title: 'Modül', dataIndex: 'module', render: moduleLabel },
            { title: 'Birim', dataIndex: 'unit', render: (u) => unitLabel(u) },
            {
              title: 'Geçerli fiyat',
              align: 'right',
              render: (_, i) =>
                i.currentPrice !== null ? (
                  <>
                    {formatUnitPrice(i.currentPrice)}
                    <div style={{ fontSize: 12, color: '#8c8c8c' }}>
                      {formatDate(i.currentValidFrom)} tarihinden beri
                    </div>
                  </>
                ) : i.module === 'Water' || i.module === 'Machine' ? (
                  <Tag color="orange">Ücret girilmedi</Tag>
                ) : (
                  '-'
                ),
            },
            {
              title: 'Sıradaki fiyat',
              align: 'right',
              render: (_, i) =>
                i.nextPrice !== null ? (
                  <>
                    {formatUnitPrice(i.nextPrice)}
                    <div style={{ fontSize: 12, color: '#8c8c8c' }}>
                      {formatDate(i.nextValidFrom)} tarihinden itibaren
                    </div>
                  </>
                ) : (
                  '-'
                ),
            },
            {
              title: '',
              render: (_, i) => (
                <Space>
                  <Button size="small" onClick={() => setSelectedId(i.id)}>
                    Geçmiş
                  </Button>
                  {canManage && (
                    <Button size="small" type="primary" onClick={() => setPriceFor(i)}>
                      Yeni fiyat
                    </Button>
                  )}
                </Space>
              ),
            },
          ]}
        />
      </Card>
      {selected && <HistoryCard item={selected} canManage={canManage} />}
      <CreateItemModal open={createOpen} onClose={() => setCreateOpen(false)} />
      <SetPriceModal item={priceFor} onClose={() => setPriceFor(null)} />
    </Space>
  );
}

function HistoryCard({ item, canManage }: { item: PriceItemDto; canManage: boolean }) {
  const history = useGetPriceHistory(item.id);
  const [voiding, setVoiding] = useState<PriceVersionRow | null>(null);
  const versions = (history.data?.data.versions ?? []) as PriceVersionRow[];
  const sorted = [...versions].sort((a, b) => b.validFrom.localeCompare(a.validFrom));
  const chartData = toChartData(versions);
  // Yürürlüğe girmemiş (gelecek tarihli) sürüm iptal edilebilir; kesin kontrol sunucudadır.
  const isFuture = (v: PriceVersionRow) => new Date(v.validFrom).getTime() > Date.now();

  return (
    <Card title={`Fiyat geçmişi: ${item.name}`}>
      {history.error && <Alert type="error" showIcon title={describeError(history.error)} />}
      {history.isPending ? (
        <Skeleton active />
      ) : (
        <>
          {chartData.length > 0 ? (
            <Suspense fallback={<Skeleton active />}>
              <PriceChart data={chartData} unit={unitLabel(item.unit)} />
            </Suspense>
          ) : (
            <Typography.Text type="secondary">Henüz fiyat girilmemiş.</Typography.Text>
          )}
          <Table<PriceVersionRow>
            style={{ marginTop: 16 }}
            rowKey="id"
            size="small"
            pagination={false}
            dataSource={sorted}
            columns={[
              { title: 'Geçerlilik başlangıcı', dataIndex: 'validFrom', render: formatDate },
              {
                title: 'Fiyat',
                align: 'right',
                render: (_, v) => (
                  <span style={isVoided(v) ? { textDecoration: 'line-through' } : undefined}>
                    {formatUnitPrice(v.price)}
                  </span>
                ),
              },
              { title: 'Not', dataIndex: 'note', render: (n: string | null) => n ?? '' },
              {
                title: 'Giren',
                dataIndex: 'createdByName',
                render: (n: string | null) => n ?? '-',
              },
              {
                title: 'Durum',
                render: (_, v) =>
                  isVoided(v) ? (
                    <Tag color="default">
                      İptal edildi{v.voidReason ? `: ${v.voidReason}` : ''}
                      {v.voidedByName ? ` (${v.voidedByName}, ${formatDate(v.voidedAt)})` : ''}
                    </Tag>
                  ) : isFuture(v) ? (
                    <Tag color="blue">Yürürlüğe girmedi</Tag>
                  ) : (
                    <Tag color="green">Yürürlükte</Tag>
                  ),
              },
              ...(canManage
                ? [
                    {
                      title: '',
                      render: (_: unknown, v: PriceVersionRow) =>
                        !isVoided(v) && isFuture(v) ? (
                          <Button size="small" danger onClick={() => setVoiding(v)}>
                            İptal et
                          </Button>
                        ) : null,
                    },
                  ]
                : []),
            ]}
          />
        </>
      )}
      <VoidVersionModal version={voiding} onClose={() => setVoiding(null)} />
    </Card>
  );
}
