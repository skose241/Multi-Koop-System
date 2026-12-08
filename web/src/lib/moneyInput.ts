export type MoneyParse = { ok: true; value: string } | { ok: false; error: string };

export interface MoneyLimits {
  /** En fazla ondalık basamak (tutar 2, birim fiyat 4). */
  maxDecimals: number;
  /** Alt sınır (dahil); ör. tutar için 0.01. */
  min?: number;
  /** Üst sınır (dahil). */
  max?: number;
}

const FORMAT = /^(\d{1,3}(\.\d{3})+|\d+)(,\d+)?$/;

/**
 * Türkçe biçimli girişi ("1.234,56") sunucuya gidecek noktalı string'e ("1234.56") çevirir.
 * "." yalnızca binlik ayracıdır (3'lü gruplarla), "," ondalıktır. Belirsiz girişler hata verir; sessizce yuvarlanmaz.
 */
export function parseMoney(text: string | null | undefined, limits: MoneyLimits): MoneyParse {
  const t = (text ?? '').trim();
  if (t === '') return { ok: false, error: 'Tutar girin.' };
  if (/[^0-9.,]/.test(t))
    return { ok: false, error: 'Yalnızca rakam, binlik için "." ve ondalık için "," kullanın.' };
  if ((t.match(/,/g) ?? []).length > 1)
    return { ok: false, error: 'Birden fazla virgül girilemez.' };
  if (!FORMAT.test(t)) {
    return {
      ok: false,
      error: 'Biçim anlaşılamadı. Örnek: 1.234,56 (binlik "." , ondalık ",").',
    };
  }
  const [intPart = '', frac = ''] = t.replace(/\./g, '').split(',');
  if (frac.length > limits.maxDecimals) {
    return {
      ok: false,
      error:
        limits.maxDecimals === 2
          ? 'En fazla 2 ondalık basamak girilebilir.'
          : `En fazla ${limits.maxDecimals} ondalık basamak girilebilir.`,
    };
  }
  const normalizedInt = intPart.replace(/^0+(?=\d)/, '');
  const value = frac ? `${normalizedInt}.${frac}` : normalizedInt;
  const n = Number(value);
  if (limits.min !== undefined && n < limits.min) {
    return { ok: false, error: `En az ${String(limits.min).replace('.', ',')} girilebilir.` };
  }
  if (limits.max !== undefined && n > limits.max) {
    return { ok: false, error: 'Girilen değer çok büyük.' };
  }
  return { ok: true, value };
}

/** Geçerli girişi binlik ayraçlı gösterime çevirir ("1234,5" -> "1.234,5"); geçersizse olduğu gibi bırakır. */
export function prettyMoney(text: string, limits: MoneyLimits): string {
  const r = parseMoney(text, { ...limits, min: undefined, max: undefined });
  if (!r.ok) return text;
  const [i = '', f] = r.value.split('.');
  const grouped = i.replace(/\B(?=(\d{3})+(?!\d))/g, '.');
  return f !== undefined ? `${grouped},${f}` : grouped;
}
