import type {
  VetItemKind,
  VetLineDto,
  VetLineInput,
  VetPriceItemDto,
  VetUnit,
} from '../../api/generated/model';
import { parseMoney } from '../../lib/moneyInput';
import { newClientId } from '../milk/ids';
import { previewLineCents, priceToText, QUANTITY_LIMITS, UNIT_PRICE_LIMITS } from './vetMath';

/** Formdaki bir kalem satırı. Sayılar kullanıcının yazdığı Türkçe metindir. */
export interface LineDraft {
  key: string;
  /** Düzeltmede mevcut kalem (ad/birim korunur; miktar ve fiyat değişir). */
  lineId: string | null;
  priceItemId: string | null;
  /** Fiyat listesinde olmayan serbest kalem. */
  free: boolean;
  kind: VetItemKind;
  name: string;
  unit: VetUnit;
  quantity: string;
  unitPrice: string;
}

export interface LineErrors {
  item?: string;
  name?: string;
  quantity?: string;
  unitPrice?: string;
}

export const emptyLine = (): LineDraft => ({
  key: newClientId(),
  lineId: null,
  priceItemId: null,
  free: false,
  kind: 'Service',
  name: '',
  unit: 'Service',
  quantity: '1',
  unitPrice: '',
});

export function lineFromItem(item: VetPriceItemDto, base: LineDraft): LineDraft {
  return {
    ...base,
    priceItemId: item.id,
    free: false,
    kind: item.kind,
    name: item.name,
    unit: item.unit,
    unitPrice: priceToText(item.currentPrice),
  };
}

export function lineFromDto(l: VetLineDto): LineDraft {
  return {
    key: l.id,
    lineId: l.id,
    priceItemId: l.priceItemId,
    free: false,
    kind: l.kind,
    name: l.name,
    unit: l.unit,
    quantity: priceToText(l.quantity),
    unitPrice: priceToText(l.unitPrice),
  };
}

/** Kalemleri doğrular; hatasızsa sunucuya gidecek girdileri döner. */
export function buildLineInputs(drafts: LineDraft[]): {
  inputs: VetLineInput[];
  errors: Record<string, LineErrors>;
  ok: boolean;
} {
  const errors: Record<string, LineErrors> = {};
  const inputs: VetLineInput[] = [];
  for (const d of drafts) {
    const e: LineErrors = {};
    if (!d.lineId && !d.priceItemId && !d.free) e.item = 'Fiyat listesinden kalem seçin.';
    if (d.free && d.name.trim() === '') e.name = 'Kalem adı zorunlu.';
    const q = parseMoney(d.quantity, QUANTITY_LIMITS);
    if (!q.ok) e.quantity = q.error;
    const p = parseMoney(d.unitPrice, UNIT_PRICE_LIMITS);
    if (!p.ok) e.unitPrice = d.unitPrice.trim() === '' ? 'Birim fiyat girin.' : p.error;
    if (Object.keys(e).length > 0) {
      errors[d.key] = e;
      continue;
    }
    if (!q.ok || !p.ok) continue;
    const base = { quantity: q.value, unitPrice: p.value };
    inputs.push(
      d.lineId
        ? { lineId: d.lineId, priceItemId: null, kind: null, name: null, unit: null, ...base }
        : d.priceItemId
          ? {
              lineId: null,
              priceItemId: d.priceItemId,
              kind: null,
              name: null,
              unit: null,
              ...base,
            }
          : {
              lineId: null,
              priceItemId: null,
              kind: d.kind,
              name: d.name.trim(),
              unit: d.unit,
              ...base,
            },
    );
  }
  return {
    inputs,
    errors,
    ok: Object.keys(errors).length === 0 && inputs.length === drafts.length,
  };
}

/** Satır tutarı önizlemesi (kuruş); geçersizse null. Yalnızca görüntü, sunucu yeniden hesaplar. */
export function previewDraftCents(d: LineDraft): bigint | null {
  const q = parseMoney(d.quantity, QUANTITY_LIMITS);
  const p = parseMoney(d.unitPrice, UNIT_PRICE_LIMITS);
  return q.ok && p.ok ? previewLineCents(q.value, p.value) : null;
}
