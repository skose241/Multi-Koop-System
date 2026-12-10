import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Alert, Button, Input, Select, Space, Table, Tag, Typography } from 'antd';
import type { VetPriceItemDto } from '../../api/generated/model';
import { MoneyInput } from '../../components/MoneyInput';
import { formatMoney, formatUnitPrice } from '../../lib/format';
import {
  buildLineInputs,
  emptyLine,
  lineFromItem,
  previewDraftCents,
  type LineDraft,
  type LineErrors,
} from './lines';
import { ITEM_KINDS, MEDICINE_UNITS, UNITS, itemKindLabel, unitLabel } from './labels';
import { QuantityInput } from './QuantityInput';
import { UNIT_PRICE_LIMITS, centsToNumber } from './vetMath';

const FREE = '__free__';

/** İşlem kalemleri: fiyat listesinden seç, miktar, birim fiyat (değiştirilebilir), satır tutarı önizlemesi. */
export function LinesEditor({
  lines,
  onChange,
  items,
  errors,
  loadingItems,
}: {
  lines: LineDraft[];
  onChange: (l: LineDraft[]) => void;
  items: VetPriceItemDto[];
  errors: Record<string, LineErrors>;
  loadingItems?: boolean;
}) {
  const patch = (key: string, p: Partial<LineDraft>) =>
    onChange(lines.map((l) => (l.key === key ? { ...l, ...p } : l)));

  let previewTotal = 0n;
  let previewable = true;
  for (const l of lines) {
    const c = previewDraftCents(l);
    if (c === null) previewable = false;
    else previewTotal += c;
  }

  return (
    <Space orientation="vertical" style={{ display: 'flex' }}>
      <Table<LineDraft>
        rowKey="key"
        size="small"
        pagination={false}
        dataSource={lines}
        locale={{ emptyText: 'Kalem eklenmedi' }}
        scroll={{ x: 'max-content' }}
        columns={[
          {
            title: 'Hizmet / ilaç',
            render: (_, l, i) => {
              const e = errors[l.key];
              if (l.lineId) {
                return (
                  <span>
                    {l.name} <Tag>{itemKindLabel(l.kind)}</Tag>
                    <div style={{ fontSize: 12, color: '#8c8c8c' }}>Birim: {unitLabel(l.unit)}</div>
                  </span>
                );
              }
              return (
                <Space orientation="vertical" size={4}>
                  <Select
                    showSearch={{ optionFilterProp: 'label' }}
                    style={{ width: 260 }}
                    aria-label={`Kalem (satır ${i + 1})`}
                    placeholder="Fiyat listesinden seçin"
                    status={e?.item ? 'error' : undefined}
                    loading={loadingItems}
                    value={l.free ? FREE : (l.priceItemId ?? undefined)}
                    options={[
                      ...items.map((it) => ({
                        value: it.id,
                        label: `${it.name} (${itemKindLabel(it.kind)}${it.currentPrice !== null ? ` · ${formatUnitPrice(it.currentPrice)}/${unitLabel(it.unit)}` : ' · fiyat yok'})`,
                      })),
                      { value: FREE, label: 'Listede yok (serbest kalem)' },
                    ]}
                    onChange={(v: string) => {
                      if (v === FREE) {
                        patch(l.key, { free: true, priceItemId: null, unitPrice: '' });
                        return;
                      }
                      const item = items.find((x) => x.id === v);
                      if (item)
                        onChange(lines.map((x) => (x.key === l.key ? lineFromItem(item, x) : x)));
                    }}
                  />
                  {l.free && (
                    <Space wrap size={4}>
                      <Input
                        style={{ width: 180 }}
                        maxLength={100}
                        placeholder="Kalem adı"
                        aria-label={`Kalem adı (satır ${i + 1})`}
                        status={e?.name ? 'error' : undefined}
                        value={l.name}
                        onChange={(ev) => patch(l.key, { name: ev.target.value })}
                      />
                      <Select
                        style={{ width: 90 }}
                        aria-label={`Tür (satır ${i + 1})`}
                        options={ITEM_KINDS}
                        value={l.kind}
                        onChange={(kind) =>
                          patch(l.key, { kind, unit: kind === 'Service' ? 'Service' : 'Package' })
                        }
                      />
                      <Select
                        style={{ width: 100 }}
                        aria-label={`Birim (satır ${i + 1})`}
                        options={
                          l.kind === 'Service'
                            ? UNITS.filter((u) => u.value === 'Service')
                            : MEDICINE_UNITS
                        }
                        value={l.unit}
                        onChange={(unit) => patch(l.key, { unit })}
                      />
                    </Space>
                  )}
                  {(e?.item ?? e?.name) && (
                    <Typography.Text type="danger">{e?.item ?? e?.name}</Typography.Text>
                  )}
                </Space>
              );
            },
          },
          {
            title: 'Miktar',
            render: (_, l, i) => (
              <>
                <QuantityInput
                  aria-label={`Miktar (satır ${i + 1})`}
                  value={l.quantity}
                  onChange={(quantity) => patch(l.key, { quantity })}
                  suffix={unitLabel(l.unit)}
                />
                {errors[l.key]?.quantity && (
                  <div style={{ color: '#cf1322', fontSize: 12 }}>{errors[l.key]?.quantity}</div>
                )}
              </>
            ),
          },
          {
            title: 'Birim fiyat',
            render: (_, l, i) => (
              <>
                <MoneyInput
                  aria-label={`Birim fiyat (satır ${i + 1})`}
                  width={130}
                  limits={UNIT_PRICE_LIMITS}
                  value={l.unitPrice}
                  onChange={(unitPrice) => patch(l.key, { unitPrice })}
                />
                {errors[l.key]?.unitPrice && (
                  <div style={{ color: '#cf1322', fontSize: 12 }}>{errors[l.key]?.unitPrice}</div>
                )}
              </>
            ),
          },
          {
            title: 'Tutar (tahmini)',
            align: 'right',
            render: (_, l) => {
              const c = previewDraftCents(l);
              return c === null ? '-' : formatMoney(centsToNumber(c));
            },
          },
          {
            title: '',
            width: 48,
            render: (_, l, i) => (
              <Button
                type="text"
                danger
                icon={<DeleteOutlined />}
                aria-label={`Satırı sil (satır ${i + 1})`}
                onClick={() => onChange(lines.filter((x) => x.key !== l.key))}
              />
            ),
          },
        ]}
      />
      <Space style={{ justifyContent: 'space-between', display: 'flex' }} wrap>
        <Button icon={<PlusOutlined />} onClick={() => onChange([...lines, emptyLine()])}>
          Kalem ekle
        </Button>
        <Typography.Text type="secondary">
          Tahmini toplam:{' '}
          <strong>{previewable ? formatMoney(centsToNumber(previewTotal)) : '-'}</strong> (kayıtlı
          tutarları sunucu hesaplar)
        </Typography.Text>
      </Space>
      {lines.some((l) => l.priceItemId && !l.lineId) && (
        <Alert
          type="info"
          showIcon
          title="Birim fiyat fiyat listesinden gelir; bu işlem için değiştirebilirsiniz. İşlemde o anki fiyat saklanır, sonradan listedeki fiyat değişse de eski işlem etkilenmez."
        />
      )}
    </Space>
  );
}

export { buildLineInputs };
