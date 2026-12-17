import { Alert, Card, Select, Space, Tabs } from 'antd';
import { useState } from 'react';
import {
  useListReservationResources,
  useListReservations,
} from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import type { ResourceKind } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { toNumber } from '../../lib/format';
import { KIND_OPTIONS } from './labels';
import { ReservationTable } from './ReservationTable';

const PAGE_SIZE = 20;

/**
 * Kullanım saatleri: "Saati girilecek işler" (onaylı, başlamış/bitmiş) ve girilmiş kullanımlar (düzeltme / geri alma).
 * Tutar hesabı sunucudadır; ekran yalnızca sunucunun tutarını gösterir.
 */
export default function ReservationUsagePage() {
  const [tab, setTab] = useState<'pending' | 'done'>('pending');
  const [kind, setKind] = useState<ResourceKind | undefined>(undefined);
  const [page, setPage] = useState(1);
  const resources = useListReservationResources({ includeInactive: true });
  const list = useListReservations({
    page,
    pageSize: PAGE_SIZE,
    ...(kind ? { kind } : {}),
    // Saati girilecek işler: başlamış onaylı işler, en eski (unutulmaya en yakın) önce; sıralama sunucuda.
    ...(tab === 'pending' ? { usageDueOnly: true } : { status: 'Completed' as const }),
  });
  // Sekme başlığındaki sayı: öbür sekmedeyken de görünsün diye ayrı (tek kayıtlık) sorgu.
  const due = useListReservations({
    page: 1,
    pageSize: 1,
    usageDueOnly: true,
    ...(kind ? { kind } : {}),
  });
  const dueCount = due.data ? toNumber(due.data.data.totalCount) : null;

  return (
    <Card title="Kullanım saatleri">
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <Alert
          type="info"
          showIcon
          title="Borç, işin gerçek saati girilince cari hesaba yazılır."
          description="Dönem kapandıktan sonra girilen saat, açık döneme 'geç girilen kullanım' olarak yazılır; gerçek tarih ve o günün saat ücreti korunur. Saati girilmeyen iş hakedişi engellemez ama hakediş taslağında uyarı olarak listelenir."
        />
        <Tabs
          activeKey={tab}
          onChange={(k) => {
            setTab(k as 'pending' | 'done');
            setPage(1);
          }}
          items={[
            {
              key: 'pending',
              label:
                dueCount === null ? 'Saati girilecek işler' : `Saati girilecek işler (${dueCount})`,
            },
            { key: 'done', label: 'Girilmiş kullanımlar' },
          ]}
        />
        <Select<ResourceKind>
          allowClear
          placeholder="Tür"
          aria-label="Tür"
          style={{ width: 150 }}
          value={kind}
          options={KIND_OPTIONS}
          onChange={(v) => {
            setKind(v);
            setPage(1);
          }}
        />
        {list.error && <Alert type="error" showIcon title={describeError(list.error)} />}
        <ReservationTable
          items={list.data?.data.items ?? []}
          loading={list.isPending}
          resources={resources.data?.data}
          emptyText={tab === 'pending' ? 'Saati girilecek iş yok' : 'Girilmiş kullanım yok'}
          pagination={{
            current: page,
            pageSize: PAGE_SIZE,
            total: toNumber(list.data?.data.totalCount),
            showSizeChanger: false,
            onChange: setPage,
          }}
        />
      </Space>
    </Card>
  );
}
