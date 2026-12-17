import { PlusOutlined } from '@ant-design/icons';
import {
  Alert,
  App,
  Button,
  Card,
  Form,
  Input,
  InputNumber,
  Modal,
  Select,
  Space,
  Switch,
  Table,
  Tag,
} from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { ApiError } from '../../api/errors';
import {
  useCreateReservationResource,
  useCreateWaterPool,
  useListReservationResources,
  useListWaterPools,
  useUpdateReservationResource,
  useUpdateWaterPool,
} from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import type { ReservationResourceDto, ResourceKind, WaterPoolDto } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { applyFieldErrors } from '../../lib/formErrors';
import { formatQuantity, formatUnitPrice, toNumber } from '../../lib/format';
import { useSingleFlight } from '../vet/useSingleFlight';
import { useRefreshReservations } from './access';
import { KIND_LABEL, KIND_OPTIONS, PoolStatusTag } from './labels';
import { ReservationSettingsCard } from './ReservationSettingsCard';
import { gapToField } from './time';

/** Kuyu, makine, havuz tanımları ve sınır ayarları (yönetim kurulu: Reservations.Rules.Manage). */
export default function ReservationDefinitionsPage() {
  const resources = useListReservationResources({ includeInactive: true });
  const pools = useListWaterPools({ includeInactive: true });
  const [resourceEdit, setResourceEdit] = useState<ReservationResourceDto | 'new' | null>(null);
  const [poolEdit, setPoolEdit] = useState<WaterPoolDto | 'new' | null>(null);
  const list = resources.data?.data ?? [];
  const noPrice = list.filter((r) => r.isActive && r.currentHourlyPrice === null);

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <ReservationSettingsCard />
      <Card
        title="Havuzlar"
        extra={
          <Button icon={<PlusOutlined />} onClick={() => setPoolEdit('new')}>
            Havuz ekle
          </Button>
        }
      >
        {pools.error && <Alert type="error" showIcon title={describeError(pools.error)} />}
        <Table<WaterPoolDto>
          rowKey="id"
          size="small"
          loading={pools.isPending}
          dataSource={pools.data?.data ?? []}
          pagination={false}
          locale={{ emptyText: 'Havuz tanımlı değil' }}
          columns={[
            { title: 'Havuz', dataIndex: 'name' },
            { title: 'Kuyu sayısı', render: (_, p) => String(toNumber(p.wellCount)) },
            { title: 'Su durumu', render: (_, p) => <PoolStatusTag status={p.waterStatus} /> },
            {
              title: 'Durum',
              render: (_, p) => (p.isActive ? <Tag color="green">Aktif</Tag> : <Tag>Pasif</Tag>),
            },
            {
              title: '',
              render: (_, p) => (
                <Button size="small" onClick={() => setPoolEdit(p)}>
                  Düzenle
                </Button>
              ),
            },
          ]}
        />
      </Card>
      <Card
        title="Kuyular ve makineler"
        extra={
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setResourceEdit('new')}>
            Kuyu / makine ekle
          </Button>
        }
      >
        <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
          <Alert
            type={noPrice.length > 0 ? 'warning' : 'info'}
            showIcon
            title={
              noPrice.length > 0
                ? `Saat ücreti girilmemiş: ${noPrice.map((r) => r.name).join(', ')}`
                : 'Saat ücretleri muhasebe tarafından Fiyatlar ekranından girilir.'
            }
            description={
              <>
                Su için tek ortak ücret, her makine için ayrı ücret vardır. Ücreti olmayan kaynağın
                kullanım saati kaydedilemez. <Link to="/fiyatlar">Fiyatlar ekranına git</Link>
              </>
            }
          />
          {resources.error && (
            <Alert type="error" showIcon title={describeError(resources.error)} />
          )}
          <Table<ReservationResourceDto>
            rowKey="id"
            size="small"
            loading={resources.isPending}
            dataSource={list}
            pagination={false}
            scroll={{ x: 'max-content' }}
            locale={{ emptyText: 'Kuyu ya da makine tanımlı değil' }}
            columns={[
              { title: 'Ad', dataIndex: 'name' },
              { title: 'Tür', render: (_, r) => KIND_LABEL[r.kind] },
              { title: 'Havuz', render: (_, r) => r.poolName ?? '-' },
              {
                title: 'Sınırlar',
                render: (_, r) => limitsText(r),
              },
              {
                title: 'Saat ücreti',
                render: (_, r) =>
                  r.currentHourlyPrice !== null ? (
                    formatUnitPrice(r.currentHourlyPrice)
                  ) : (
                    <Tag color="orange">Ücret girilmedi</Tag>
                  ),
              },
              {
                title: 'Durum',
                render: (_, r) => (r.isActive ? <Tag color="green">Aktif</Tag> : <Tag>Pasif</Tag>),
              },
              {
                title: '',
                render: (_, r) => (
                  <Button size="small" onClick={() => setResourceEdit(r)}>
                    Düzenle
                  </Button>
                ),
              },
            ]}
          />
        </Space>
      </Card>
      <PoolModal target={poolEdit} onClose={() => setPoolEdit(null)} />
      <ResourceModal
        target={resourceEdit}
        pools={pools.data?.data ?? []}
        onClose={() => setResourceEdit(null)}
      />
    </Space>
  );
}

function limitsText(r: ReservationResourceDto): string {
  if (r.kind === 'Well') return 'Kooperatif ayarındaki su sınırları';
  const parts: string[] = [];
  parts.push(
    r.maxHours !== null ? `üst sınır ${formatQuantity(r.maxHours)} saat` : 'üst sınır yok',
  );
  if (r.minGapHours !== null) {
    const g = gapToField(toNumber(r.minGapHours));
    parts.push(`ara ${formatQuantity(g.value)} ${g.unit === 'day' ? 'gün' : 'saat'}`);
  } else {
    parts.push('ara süresi yok');
  }
  return parts.join(', ');
}

function PoolModal({
  target,
  onClose,
}: {
  target: WaterPoolDto | 'new' | null;
  onClose: () => void;
}) {
  return (
    <Modal
      open={target !== null}
      title={target === 'new' ? 'Havuz ekle' : 'Havuzu düzenle'}
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      {target && <PoolForm target={target} onClose={onClose} />}
    </Modal>
  );
}

function PoolForm({ target, onClose }: { target: WaterPoolDto | 'new'; onClose: () => void }) {
  const { message } = App.useApp();
  const refresh = useRefreshReservations();
  const create = useCreateWaterPool();
  const update = useUpdateWaterPool();
  const guard = useSingleFlight();
  const [form] = Form.useForm<{ name: string; isActive: boolean }>();
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const existing = target === 'new' ? null : target;

  const finish = async (v: { name: string; isActive: boolean }) => {
    setError(null);
    setPending(true);
    try {
      if (existing) {
        await update.mutateAsync({
          id: existing.id,
          data: { name: v.name.trim(), isActive: v.isActive },
        });
      } else {
        await create.mutateAsync({ data: { name: v.name.trim() } });
      }
      void message.success(existing ? 'Havuz güncellendi.' : 'Havuz eklendi.');
      await refresh();
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    } finally {
      setPending(false);
    }
  };

  return (
    <Form
      form={form}
      layout="vertical"
      requiredMark={false}
      initialValues={{ name: existing?.name ?? '', isActive: existing?.isActive ?? true }}
      onFinish={(v) => void guard(() => finish(v))}
    >
      <Form.Item
        label="Havuz adı"
        name="name"
        rules={[{ required: true, whitespace: true, message: 'Ad girin.' }]}
      >
        <Input maxLength={60} />
      </Form.Item>
      {existing && (
        <Form.Item
          label="Aktif"
          name="isActive"
          valuePropName="checked"
          extra="Havuzlar silinmez; pasifleştirilen havuzun kuyularına yeni talep alınmaz."
        >
          <Switch aria-label="Aktif" />
        </Form.Item>
      )}
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" htmlType="submit" loading={pending}>
          Kaydet
        </Button>
      </Space>
    </Form>
  );
}

interface ResourceValues {
  kind: ResourceKind;
  name: string;
  poolId?: string;
  maxHours?: number | null;
  minGapHours?: number | null;
  note?: string;
  isActive: boolean;
}

function ResourceModal({
  target,
  pools,
  onClose,
}: {
  target: ReservationResourceDto | 'new' | null;
  pools: WaterPoolDto[];
  onClose: () => void;
}) {
  return (
    <Modal
      open={target !== null}
      title={target === 'new' ? 'Kuyu / makine ekle' : 'Kuyu / makineyi düzenle'}
      footer={null}
      width={560}
      onCancel={onClose}
      destroyOnHidden
    >
      {target && <ResourceForm target={target} pools={pools} onClose={onClose} />}
    </Modal>
  );
}

function ResourceForm({
  target,
  pools,
  onClose,
}: {
  target: ReservationResourceDto | 'new';
  pools: WaterPoolDto[];
  onClose: () => void;
}) {
  const { message } = App.useApp();
  const refresh = useRefreshReservations();
  const create = useCreateReservationResource();
  const update = useUpdateReservationResource();
  const guard = useSingleFlight();
  const [form] = Form.useForm<ResourceValues>();
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const existing = target === 'new' ? null : target;
  const kind: ResourceKind | undefined = Form.useWatch('kind', form) ?? existing?.kind ?? 'Well';

  const finish = async (v: ResourceValues) => {
    setError(null);
    setPending(true);
    const machine = (existing?.kind ?? v.kind) === 'Machine';
    const note = v.note && v.note.trim() !== '' ? v.note.trim() : null;
    const common = {
      name: v.name.trim(),
      poolId: machine ? null : (v.poolId ?? null),
      // Kuyunun sınırları kooperatif ayarındandır; yalnızca makinede isteğe bağlı sınır girilir (boş = sınır yok).
      maxHours: machine ? (v.maxHours ?? null) : null,
      minGapHours: machine ? (v.minGapHours ?? null) : null,
      note,
    };
    try {
      if (existing) {
        await update.mutateAsync({ id: existing.id, data: { ...common, isActive: v.isActive } });
      } else {
        await create.mutateAsync({ data: { kind: v.kind, ...common } });
      }
      void message.success(existing ? 'Güncellendi.' : 'Eklendi.');
      await refresh();
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    } finally {
      setPending(false);
    }
  };

  return (
    <Form<ResourceValues>
      form={form}
      layout="vertical"
      requiredMark={false}
      initialValues={{
        kind: existing?.kind ?? 'Well',
        name: existing?.name ?? '',
        poolId: existing?.poolId ?? undefined,
        maxHours: existing?.maxHours !== null && existing ? toNumber(existing.maxHours) : null,
        minGapHours:
          existing?.minGapHours !== null && existing ? toNumber(existing.minGapHours) : null,
        note: existing?.note ?? '',
        isActive: existing?.isActive ?? true,
      }}
      onFinish={(v) => void guard(() => finish(v))}
    >
      <Form.Item label="Tür" name="kind">
        <Select aria-label="Tür" disabled={existing !== null} options={KIND_OPTIONS} />
      </Form.Item>
      <Form.Item
        label="Ad"
        name="name"
        rules={[{ required: true, whitespace: true, message: 'Ad girin.' }]}
        extra="En çok 60 karakter (onay SMS'ine sığması için)."
      >
        <Input maxLength={60} />
      </Form.Item>
      {kind === 'Well' ? (
        <Form.Item
          label="Havuz"
          name="poolId"
          rules={[{ required: true, message: 'Kuyunun bağlı olduğu havuzu seçin.' }]}
        >
          <Select
            aria-label="Havuz"
            placeholder="Havuz seçin"
            options={pools
              .filter((p) => p.isActive || p.id === existing?.poolId)
              .map((p) => ({ value: p.id, label: p.name }))}
          />
        </Form.Item>
      ) : (
        <>
          <Form.Item
            label="Tek seferlik üst sınır (saat, isteğe bağlı)"
            name="maxHours"
            extra="Boş bırakılırsa makinede üst sınır yoktur."
          >
            <InputNumber
              min={0.5}
              max={24}
              step={0.5}
              precision={1}
              aria-label="Makine üst sınırı (saat)"
            />
          </Form.Item>
          <Form.Item
            label="İki rezervasyon arası en az süre (saat, isteğe bağlı)"
            name="minGapHours"
            extra="Aynı hane + aynı makine için. Boş bırakılırsa sınır yoktur."
          >
            <InputNumber min={0} precision={0} aria-label="Makine ara süresi (saat)" />
          </Form.Item>
        </>
      )}
      <Form.Item label="İç not (yalnızca personel görür)" name="note">
        <Input.TextArea rows={2} maxLength={300} showCount />
      </Form.Item>
      {existing && (
        <Form.Item
          label="Aktif"
          name="isActive"
          valuePropName="checked"
          extra="Silinmez; pasifleştirilen kaynağa yeni talep alınmaz."
        >
          <Switch aria-label="Aktif" />
        </Form.Item>
      )}
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" htmlType="submit" loading={pending}>
          Kaydet
        </Button>
      </Space>
    </Form>
  );
}
