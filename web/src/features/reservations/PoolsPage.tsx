import { Alert, App, Button, Card, Drawer, Form, Input, Modal, Radio, Space, Table } from 'antd';
import { useState } from 'react';
import {
  useListAffectedReservations,
  useListPoolStatusHistory,
  useListReservationResources,
  useListWaterPools,
  useSetPoolWaterStatus,
} from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import type { PoolStatusChangeDto, PoolWaterStatus, WaterPoolDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { describeError } from '../../lib/errorMessages';
import { formatDateTime, toNumber } from '../../lib/format';
import { useSingleFlight } from '../vet/useSingleFlight';
import { useRefreshReservations, useReservationAccess } from './access';
import { POOL_STATUS_LABEL, PoolStatusTag, describeReservationError } from './labels';
import { ReservationTable } from './ReservationTable';

const STATUS_OPTIONS = (Object.keys(POOL_STATUS_LABEL) as PoolWaterStatus[]).map((value) => ({
  value,
  label: POOL_STATUS_LABEL[value],
}));

/** Havuz su durumu (Yeterli / Az / Yok): sucu değiştirir; geçmiş ve etkilenen gelecekteki rezervasyonlar görünür. */
export default function PoolsPage() {
  const access = useReservationAccess();
  const { hasAnyPermission } = useAuth();
  const canHistory = hasAnyPermission([P.WaterApprove, P.ReservationsRulesManage]);
  const pools = useListWaterPools({ includeInactive: true });
  const [editing, setEditing] = useState<WaterPoolDto | null>(null);
  const [history, setHistory] = useState<WaterPoolDto | null>(null);
  const [expanded, setExpanded] = useState<string[]>([]);

  return (
    <Card title="Havuz su durumu">
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <Alert
          type="info"
          showIcon
          title="Havuzda su yoksa o havuzun kuyularına yeni talep alınamaz ve onay verilemez."
          description="Önceden onaylanmış rezervasyonlar kendiliğinden iptal olmaz; etkilenenleri listeden görüp haneleri arayarak tek tek iptal edin ya da yeniden planlayın."
        />
        {pools.error && <Alert type="error" showIcon title={describeError(pools.error)} />}
        <Table<WaterPoolDto>
          rowKey="id"
          size="small"
          loading={pools.isPending}
          dataSource={pools.data?.data ?? []}
          pagination={false}
          locale={{ emptyText: 'Havuz tanımlı değil' }}
          scroll={{ x: 'max-content' }}
          expandable={{
            expandedRowKeys: expanded,
            onExpandedRowsChange: (keys) => setExpanded(keys.map(String)),
            rowExpandable: (p) => access.canSetPoolStatus && p.waterStatus === 'None',
            expandedRowRender: (p) => <AffectedList poolId={p.id} />,
          }}
          columns={[
            { title: 'Havuz', render: (_, p) => (p.isActive ? p.name : `${p.name} (pasif)`) },
            { title: 'Kuyu sayısı', render: (_, p) => String(toNumber(p.wellCount)) },
            { title: 'Su durumu', render: (_, p) => <PoolStatusTag status={p.waterStatus} /> },
            {
              title: 'Son değişiklik',
              render: (_, p) =>
                p.statusChangedAt ? (
                  <Space orientation="vertical" size={0}>
                    <span>
                      {formatDateTime(p.statusChangedAt)}
                      {p.statusChangedByName ? ` · ${p.statusChangedByName}` : ''}
                    </span>
                    {p.statusNote && <span style={{ color: '#8c8c8c' }}>{p.statusNote}</span>}
                  </Space>
                ) : (
                  '-'
                ),
            },
            {
              title: '',
              render: (_, p) => (
                <Space>
                  {access.canSetPoolStatus && p.isActive && (
                    <Button size="small" type="primary" onClick={() => setEditing(p)}>
                      Durumu değiştir
                    </Button>
                  )}
                  {canHistory && (
                    <Button size="small" onClick={() => setHistory(p)}>
                      Geçmiş
                    </Button>
                  )}
                </Space>
              ),
            },
          ]}
        />
      </Space>
      <StatusModal
        pool={editing}
        onClose={() => setEditing(null)}
        onSaved={(p, status) => {
          if (status === 'None') setExpanded((k) => [...new Set([...k, p.id])]);
        }}
      />
      <HistoryDrawer pool={history} onClose={() => setHistory(null)} />
    </Card>
  );
}

/** "Yok" havuzdaki henüz bitmemiş onaylı/bekleyen rezervasyonlar; kendiliğinden iptal olmadıkları açıkça yazılır. */
function AffectedList({ poolId, enabled = true }: { poolId: string; enabled?: boolean }) {
  const affected = useListAffectedReservations(poolId, { query: { enabled } });
  const resources = useListReservationResources({ kind: 'Well' });
  const items = affected.data?.data ?? [];
  return (
    <Space orientation="vertical" style={{ display: 'flex' }}>
      <Alert
        type="warning"
        showIcon
        title={
          affected.isPending
            ? 'Etkilenen rezervasyonlar yükleniyor...'
            : items.length === 0
              ? 'Bu havuzda etkilenen rezervasyon yok.'
              : `${items.length} rezervasyon bu havuzdaki kuyularda henüz bitmedi. Bunlar kendiliğinden iptal olmaz.`
        }
        description={
          items.length > 0
            ? 'Haneleri arayıp iptal edin ya da yeniden planlayın; iptal için ayrıntı ekranını kullanın.'
            : undefined
        }
      />
      {affected.error && <Alert type="error" showIcon title={describeError(affected.error)} />}
      {items.length > 0 && (
        <ReservationTable items={items} resources={resources.data?.data} withActions={false} />
      )}
    </Space>
  );
}

function StatusModal({
  pool,
  onClose,
  onSaved,
}: {
  pool: WaterPoolDto | null;
  onClose: () => void;
  onSaved: (pool: WaterPoolDto, status: PoolWaterStatus) => void;
}) {
  return (
    <Modal
      open={pool !== null}
      title={pool ? `${pool.name}: su durumu` : ''}
      footer={null}
      width={720}
      onCancel={onClose}
      destroyOnHidden
    >
      {pool && <StatusForm pool={pool} onClose={onClose} onSaved={onSaved} />}
    </Modal>
  );
}

function StatusForm({
  pool,
  onClose,
  onSaved,
}: {
  pool: WaterPoolDto;
  onClose: () => void;
  onSaved: (pool: WaterPoolDto, status: PoolWaterStatus) => void;
}) {
  const { message } = App.useApp();
  const refresh = useRefreshReservations();
  const setStatus = useSetPoolWaterStatus();
  const guard = useSingleFlight();
  const [status, setSelected] = useState<PoolWaterStatus>(pool.waterStatus);
  const [note, setNote] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [pending, setPending] = useState(false);

  const submit = async () => {
    setError(null);
    setPending(true);
    try {
      await setStatus.mutateAsync({
        id: pool.id,
        data: { status, note: note.trim() === '' ? null : note.trim() },
      });
      void message.success(`Su durumu "${POOL_STATUS_LABEL[status]}" olarak kaydedildi.`);
      await refresh();
      onSaved(pool, status);
      onClose();
    } catch (e) {
      setError(e);
    } finally {
      setPending(false);
    }
  };

  return (
    <Form layout="vertical" requiredMark={false} onFinish={() => void guard(submit)}>
      <Form.Item label="Su durumu">
        <Radio.Group
          aria-label="Su durumu"
          optionType="button"
          buttonStyle="solid"
          value={status}
          options={STATUS_OPTIONS}
          onChange={(e) => setSelected(e.target.value as PoolWaterStatus)}
        />
      </Form.Item>
      {status === 'None' && (
        <div style={{ marginBottom: 16 }}>
          <AffectedList poolId={pool.id} />
        </div>
      )}
      <Form.Item label="Not (isteğe bağlı)">
        <Input.TextArea
          aria-label="Not"
          rows={2}
          maxLength={300}
          showCount
          value={note}
          onChange={(e) => setNote(e.target.value)}
        />
      </Form.Item>
      {error != null && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title={describeReservationError(error)}
        />
      )}
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" htmlType="submit" loading={pending}>
          Kaydet
        </Button>
      </Space>
    </Form>
  );
}

function HistoryDrawer({ pool, onClose }: { pool: WaterPoolDto | null; onClose: () => void }) {
  const [page, setPage] = useState(1);
  const history = useListPoolStatusHistory(
    pool?.id ?? '',
    { page, pageSize: 20 },
    { query: { enabled: pool !== null } },
  );
  return (
    <Drawer
      open={pool !== null}
      title={pool ? `${pool.name}: su durumu geçmişi` : ''}
      size={560}
      onClose={() => {
        setPage(1);
        onClose();
      }}
      destroyOnHidden
    >
      {history.error && <Alert type="error" showIcon title={describeError(history.error)} />}
      <Table<PoolStatusChangeDto>
        rowKey="id"
        size="small"
        loading={history.isPending}
        dataSource={history.data?.data.items ?? []}
        locale={{ emptyText: 'Geçmiş kaydı yok' }}
        pagination={{
          current: page,
          pageSize: 20,
          total: toNumber(history.data?.data.totalCount),
          showSizeChanger: false,
          onChange: setPage,
        }}
        columns={[
          { title: 'Tarih', render: (_, c) => formatDateTime(c.changedAt) },
          { title: 'Durum', render: (_, c) => POOL_STATUS_LABEL[c.status] },
          { title: 'Değiştiren', render: (_, c) => c.changedByName ?? '-' },
          { title: 'Not', render: (_, c) => c.note ?? '-' },
        ]}
      />
    </Drawer>
  );
}
