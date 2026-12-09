import { PlusOutlined } from '@ant-design/icons';
import { useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  App,
  Button,
  Card,
  Checkbox,
  Drawer,
  Form,
  Input,
  Modal,
  Select,
  Space,
  Switch,
  Table,
  Tag,
} from 'antd';
import { useState } from 'react';
import {
  useCreateVetPriceItem,
  useGetVetPriceHistory,
  useListVetPriceItems,
  useSetVetPrice,
  useUpdateVetPriceItem,
} from '../../api/generated/endpoints/veteriner/veteriner';
import type {
  VetItemKind,
  VetPriceItemDto,
  VetPriceVersionDto,
  VetUnit,
} from '../../api/generated/model';
import { MoneyInput, moneyRule } from '../../components/MoneyInput';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatDateTime, formatUnitPrice } from '../../lib/format';
import { parseMoney } from '../../lib/moneyInput';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { ITEM_KINDS, MEDICINE_UNITS, itemKindLabel, unitLabel } from './labels';
import { UNIT_PRICE_LIMITS, priceToText } from './vetMath';

export default function PriceListPage() {
  const [inactive, setInactive] = useState(false);
  const [createOpen, setCreateOpen] = useState(false);
  const [priceFor, setPriceFor] = useState<VetPriceItemDto | null>(null);
  const [editFor, setEditFor] = useState<VetPriceItemDto | null>(null);
  const [historyFor, setHistoryFor] = useState<VetPriceItemDto | null>(null);
  const { data, isPending, error } = useListVetPriceItems(
    inactive ? { includeInactive: true } : {},
  );

  return (
    <Card
      title="Fiyat listem"
      extra={
        <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreateOpen(true)}>
          Yeni kalem
        </Button>
      }
    >
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <Alert
          type="info"
          showIcon
          title="Fiyat değişikliği yalnızca yeni girilecek işlemleri etkiler. Daha önce girilmiş işlemler, girildikleri andaki fiyatı korur. İşlem girerken birim fiyatı işlem bazında değiştirebilirsiniz."
        />
        <span>
          <Switch checked={inactive} aria-label="Pasifler dahil" onChange={setInactive} /> Pasif
          kalemler dahil
        </span>
        {error && <Alert type="error" showIcon title={describeError(error)} />}
        <Table<VetPriceItemDto>
          rowKey="id"
          loading={isPending}
          dataSource={data?.data ?? []}
          pagination={false}
          locale={{ emptyText: 'Kalem yok' }}
          columns={[
            { title: 'Kalem', dataIndex: 'name' },
            { title: 'Tür', render: (_, i) => itemKindLabel(i.kind) },
            { title: 'Birim', render: (_, i) => unitLabel(i.unit) },
            {
              title: 'Güncel fiyat',
              align: 'right',
              render: (_, i) =>
                i.currentPrice !== null ? (
                  <>
                    {formatUnitPrice(i.currentPrice)}
                    <div style={{ fontSize: 12, color: '#8c8c8c' }}>
                      {formatDate(i.priceValidFrom)} tarihinden beri
                    </div>
                  </>
                ) : (
                  '-'
                ),
            },
            {
              title: 'Durum',
              render: (_, i) => (i.isActive ? <Tag color="green">Aktif</Tag> : <Tag>Pasif</Tag>),
            },
            {
              title: '',
              render: (_, i) => (
                <Space wrap>
                  <Button size="small" onClick={() => setPriceFor(i)}>
                    Fiyat değiştir
                  </Button>
                  <Button size="small" onClick={() => setEditFor(i)}>
                    Düzenle
                  </Button>
                  <Button size="small" onClick={() => setHistoryFor(i)}>
                    Geçmiş
                  </Button>
                </Space>
              ),
            },
          ]}
        />
      </Space>
      <CreateItemModal open={createOpen} onClose={() => setCreateOpen(false)} />
      <SetPriceModal item={priceFor} onClose={() => setPriceFor(null)} />
      <EditItemModal item={editFor} onClose={() => setEditFor(null)} />
      <HistoryDrawer item={historyFor} onClose={() => setHistoryFor(null)} />
    </Card>
  );
}

function useDone() {
  const client = useQueryClient();
  const { message } = App.useApp();
  return async (text: string) => {
    await invalidateByPrefix(client, '/api/vet/price-items');
    void message.success(text);
  };
}

function CreateItemModal({ open, onClose }: { open: boolean; onClose: () => void }) {
  const [form] = Form.useForm<{ name: string; kind: VetItemKind; unit: VetUnit; price: string }>();
  const create = useCreateVetPriceItem();
  const done = useDone();
  const [error, setError] = useState<string | null>(null);
  const kind = Form.useWatch('kind', form) ?? 'Service';

  return (
    <Modal open={open} title="Yeni kalem" footer={null} onCancel={onClose} destroyOnHidden>
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form
        form={form}
        layout="vertical"
        requiredMark={false}
        initialValues={{ name: '', kind: 'Service', unit: 'Service', price: '' }}
        onFinish={async (v) => {
          if (create.isPending) return;
          setError(null);
          const p = parseMoney(v.price, UNIT_PRICE_LIMITS);
          if (!p.ok) return;
          try {
            await create.mutateAsync({
              data: { name: v.name.trim(), kind: v.kind, unit: v.unit, price: p.value },
            });
            await done('Kalem eklendi.');
            onClose();
          } catch (e) {
            setError(describeError(e));
          }
        }}
      >
        <Form.Item
          label="Ad"
          name="name"
          rules={[{ required: true, whitespace: true, message: 'Ad zorunludur.' }]}
        >
          <Input maxLength={100} />
        </Form.Item>
        <Form.Item label="Tür" name="kind">
          <Select
            style={{ width: 160 }}
            options={ITEM_KINDS}
            onChange={(k: VetItemKind) =>
              form.setFieldValue('unit', k === 'Service' ? 'Service' : 'Package')
            }
          />
        </Form.Item>
        <Form.Item
          label="Birim"
          name="unit"
          extra="Hizmet için birim 'Hizmet'; ilaç için paket/doz/ml/adet/g."
        >
          <Select
            style={{ width: 160 }}
            options={kind === 'Service' ? [{ value: 'Service', label: 'Hizmet' }] : MEDICINE_UNITS}
          />
        </Form.Item>
        <Form.Item label="Fiyat" name="price" rules={[moneyRule(UNIT_PRICE_LIMITS)]}>
          <MoneyInput limits={UNIT_PRICE_LIMITS} aria-label="Fiyat" />
        </Form.Item>
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" htmlType="submit" loading={create.isPending}>
            Ekle
          </Button>
        </Space>
      </Form>
    </Modal>
  );
}

function SetPriceModal({ item, onClose }: { item: VetPriceItemDto | null; onClose: () => void }) {
  const setPrice = useSetVetPrice();
  const done = useDone();
  const [error, setError] = useState<string | null>(null);
  return (
    <Modal
      open={item !== null}
      title="Fiyat değiştir"
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      {item && (
        <Form
          layout="vertical"
          requiredMark={false}
          initialValues={{ price: priceToText(item.currentPrice) }}
          onFinish={async (v: { price: string }) => {
            if (setPrice.isPending) return;
            setError(null);
            const p = parseMoney(v.price, UNIT_PRICE_LIMITS);
            if (!p.ok) return;
            try {
              await setPrice.mutateAsync({ id: item.id, data: { price: p.value } });
              await done('Yeni fiyat kaydedildi.');
              onClose();
            } catch (e) {
              setError(describeError(e));
            }
          }}
        >
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            title={`${item.name}: yeni fiyat şu andan itibaren geçerli olur ve yalnızca yeni işlemleri etkiler; eski işlemler kendi fiyatını korur. Fiyat geçmişi değiştirilemez.`}
          />
          {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
          <Form.Item label="Yeni fiyat" name="price" rules={[moneyRule(UNIT_PRICE_LIMITS)]}>
            <MoneyInput limits={UNIT_PRICE_LIMITS} aria-label="Yeni fiyat" />
          </Form.Item>
          <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
            <Button onClick={onClose}>Vazgeç</Button>
            <Button type="primary" htmlType="submit" loading={setPrice.isPending}>
              Kaydet
            </Button>
          </Space>
        </Form>
      )}
    </Modal>
  );
}

function EditItemModal({ item, onClose }: { item: VetPriceItemDto | null; onClose: () => void }) {
  const update = useUpdateVetPriceItem();
  const done = useDone();
  const [error, setError] = useState<string | null>(null);
  return (
    <Modal
      open={item !== null}
      title="Kalemi düzenle"
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      {item && (
        <Form
          layout="vertical"
          requiredMark={false}
          initialValues={{ name: item.name, isActive: item.isActive }}
          onFinish={async (v: { name: string; isActive: boolean }) => {
            if (update.isPending) return;
            setError(null);
            try {
              await update.mutateAsync({
                id: item.id,
                data: { name: v.name.trim(), isActive: v.isActive },
              });
              await done('Kalem güncellendi.');
              onClose();
            } catch (e) {
              setError(describeError(e));
            }
          }}
        >
          {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
          <Form.Item
            label="Ad"
            name="name"
            rules={[{ required: true, whitespace: true, message: 'Ad zorunludur.' }]}
          >
            <Input maxLength={100} />
          </Form.Item>
          <Form.Item
            name="isActive"
            valuePropName="checked"
            extra="Pasif kalem yeni işlemlerde seçilemez; eski işlemler etkilenmez. Tür ve birim değişmez."
          >
            <Checkbox>Aktif</Checkbox>
          </Form.Item>
          <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
            <Button onClick={onClose}>Vazgeç</Button>
            <Button type="primary" htmlType="submit" loading={update.isPending}>
              Kaydet
            </Button>
          </Space>
        </Form>
      )}
    </Modal>
  );
}

function HistoryDrawer({ item, onClose }: { item: VetPriceItemDto | null; onClose: () => void }) {
  const { data, isPending, error } = useGetVetPriceHistory(item?.id ?? '', {
    query: { enabled: item !== null },
  });
  return (
    <Drawer
      open={item !== null}
      onClose={onClose}
      title={`Fiyat geçmişi · ${item?.name ?? ''}`}
      size={460}
      destroyOnHidden
    >
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      <Table<VetPriceVersionDto>
        rowKey="id"
        size="small"
        loading={isPending}
        pagination={false}
        dataSource={data?.data ?? []}
        columns={[
          { title: 'Geçerlilik başlangıcı', render: (_, v) => formatDateTime(v.validFrom) },
          { title: 'Fiyat', align: 'right', render: (_, v) => formatUnitPrice(v.price) },
        ]}
      />
    </Drawer>
  );
}
