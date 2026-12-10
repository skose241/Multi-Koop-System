import { Alert, DatePicker, Input, Select, Space, Typography } from 'antd';
import dayjs from 'dayjs';
import type { Dispatch, SetStateAction } from 'react';
import type { AnimalDto, VetPriceItemDto } from '../../api/generated/model';
import { WALL_FORMAT } from '../../lib/turkeyTime';
import { CHECK_KINDS } from './labels';
import { LinesEditor } from './LinesEditor';
import type { DraftErrors, RecordDraft } from './recordDraft';

const labelStyle = { display: 'block', fontWeight: 500, margin: '12px 0 4px' } as const;
const errStyle = { color: '#cf1322', fontSize: 12 } as const;

function Field({
  label,
  error,
  hint,
  children,
}: {
  label: string;
  error?: string;
  hint?: string;
  children: React.ReactNode;
}) {
  return (
    <div>
      <label style={labelStyle}>{label}</label>
      {children}
      {error ? (
        <div style={errStyle}>{error}</div>
      ) : (
        hint && <div style={{ color: '#8c8c8c', fontSize: 12 }}>{hint}</div>
      )}
    </div>
  );
}

/** İşlem formu gövdesi (yeni işlem ve düzeltmede ortak). Müşteri seçimi sayfaya aittir. */
export function RecordFormBody({
  draft,
  setDraft,
  errors,
  animals,
  priceItems,
  loadingItems,
  loadingAnimals,
}: {
  draft: RecordDraft;
  setDraft: Dispatch<SetStateAction<RecordDraft>>;
  errors: DraftErrors;
  animals: Pick<AnimalDto, 'id' | 'earTag' | 'name'>[];
  priceItems: VetPriceItemDto[];
  loadingItems?: boolean;
  loadingAnimals?: boolean;
}) {
  const set = (p: Partial<RecordDraft>) => setDraft((d) => ({ ...d, ...p }));

  return (
    <div>
      <Field label="İşlem tarihi ve saati (Türkiye saati)" error={errors.wall}>
        <DatePicker
          showTime={{ format: 'HH:mm' }}
          format="DD.MM.YYYY HH:mm"
          allowClear={false}
          aria-label="İşlem tarihi ve saati"
          value={dayjs(draft.wall, WALL_FORMAT)}
          onChange={(d) => {
            if (d) set({ wall: d.format(WALL_FORMAT), wallTouched: true });
          }}
        />
      </Field>
      <Field label="Hayvanlar (isteğe bağlı)" hint="Seçilen müşterinin aktif hayvanları.">
        <Select
          mode="multiple"
          style={{ width: '100%', maxWidth: 520 }}
          aria-label="Hayvanlar"
          placeholder="Küpe numarası ile seçin"
          loading={loadingAnimals}
          value={draft.animalIds}
          optionFilterProp="label"
          options={animals.map((a) => ({
            value: a.id,
            label: a.name ? `${a.earTag} · ${a.name}` : a.earTag,
          }))}
          onChange={(animalIds: string[]) => set({ animalIds })}
          notFoundContent="Bu müşteriye kayıtlı aktif hayvan yok"
        />
      </Field>
      <Field label="İşlem açıklaması" error={errors.description} hint="Çiftçi bu açıklamayı görür.">
        <Input.TextArea
          rows={3}
          maxLength={1000}
          showCount
          aria-label="İşlem açıklaması"
          status={errors.description ? 'error' : undefined}
          value={draft.description}
          onChange={(e) => set({ description: e.target.value })}
        />
      </Field>
      <Field label="İç not" error={errors.internalNote}>
        <Alert
          type="warning"
          showIcon
          style={{ marginBottom: 4, maxWidth: 520 }}
          title="Çiftçi görmez. Yalnızca siz görürsünüz."
        />
        <Input.TextArea
          rows={2}
          maxLength={1000}
          showCount
          aria-label="İç not"
          value={draft.internalNote}
          onChange={(e) => set({ internalNote: e.target.value })}
        />
      </Field>
      <Typography.Title level={5} style={{ marginTop: 16 }}>
        Kalemler
      </Typography.Title>
      <LinesEditor
        lines={draft.lines}
        onChange={(lines) => set({ lines })}
        items={priceItems}
        errors={errors.lineErrors}
        loadingItems={loadingItems}
      />
      {errors.lines && <div style={errStyle}>{errors.lines}</div>}
      <Field
        label="Sonraki kontrol (isteğe bağlı)"
        error={errors.nextCheckDate}
        hint="Müşteriye bir gün önce uygulama içi hatırlatma gider; yaklaşan kontroller listenizde görünür."
      >
        <Space wrap>
          <DatePicker
            format="DD.MM.YYYY"
            aria-label="Sonraki kontrol tarihi"
            value={draft.nextCheckDate ? dayjs(draft.nextCheckDate) : null}
            disabledDate={(d) => d.format('YYYY-MM-DD') < draft.wall.slice(0, 10)}
            onChange={(d) => set({ nextCheckDate: d ? d.format('YYYY-MM-DD') : null })}
          />
          <Select
            style={{ width: 140 }}
            aria-label="Kontrol türü"
            disabled={!draft.nextCheckDate}
            options={CHECK_KINDS}
            value={draft.nextCheckKind}
            onChange={(nextCheckKind) => set({ nextCheckKind })}
          />
        </Space>
      </Field>
    </div>
  );
}
