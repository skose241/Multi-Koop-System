/**
 * Para: kayan noktalı sayı kullanılmaz. Tutarlar metin olarak taşınır, karşılaştırma ve toplama kuruş (BigInt) ile yapılır.
 * Giriş Türkçe biçimlidir: "." binlik, "," ondalık. Virgül yokken tek nokta + 1-2 hane de ondalık sayılır
 * ("12.5" = 12,50; "1250.50" = 1.250,50; "1.25" = 1,25); nokta + tam 3 hane binliktir ("1.250" = 1250,
 * "12.500" = 12500). "1.250.50" gibi karışık girişler hata verir; sessizce yuvarlanmaz. Sonuç ekranda
 * biçimli tutar olarak özetlenir.
 */
export interface MoneyLimits {
  /** En az (kuruş, dahil). */
  minCents: bigint;
  /** En çok (kuruş, dahil). */
  maxCents: bigint;
}

/** Avans ve kasa tutarı sınırı (sunucudaki varsayılanla aynı; son söz sunucuda). */
export const ADVANCE_LIMITS: MoneyLimits = { minCents: 1n, maxCents: 10_000_000_000n };
/** Veresiye fişi sınırı (sunucudaki varsayılan `Shop:MaxSaleAmount` ile aynı; son söz sunucuda). */
export const SALE_LIMITS: MoneyLimits = { minCents: 1n, maxCents: 100_000_000n };

export type MoneyParse = { ok: true; value: string; cents: bigint } | { ok: false; error: string };

const TURKISH_FORMAT = /^(\d{1,3}(\.\d{3})+|\d+)(,\d+)?$/;
/** Virgülsüz, tek nokta + 1-2 hane: ondalık. */
const DOT_DECIMAL = /^\d+\.\d{1,2}$/;
const EXAMPLE = 'Örnek: 1.250,50';

export function parseMoneyInput(text: string | null | undefined, limits: MoneyLimits): MoneyParse {
  const t = (text ?? '').trim();
  if (t === '') return { ok: false, error: 'Tutarı yazın.' };
  if (/[^0-9.,]/.test(t)) {
    return { ok: false, error: `Yalnızca rakam yazın. Kuruş için virgül kullanın. ${EXAMPLE}` };
  }
  if ((t.match(/,/g) ?? []).length > 1) {
    return { ok: false, error: `Birden fazla virgül yazılamaz. ${EXAMPLE}` };
  }
  const dotDecimal = !t.includes(',') && DOT_DECIMAL.test(t);
  if (!dotDecimal && !TURKISH_FORMAT.test(t)) {
    return { ok: false, error: `Tutar anlaşılamadı. Kuruş için virgül kullanın. ${EXAMPLE}` };
  }
  const [intPart = '', frac = ''] = dotDecimal ? t.split('.') : t.replace(/\./g, '').split(',');
  if (frac.length > 2) return { ok: false, error: 'En fazla 2 basamak kuruş yazılabilir.' };
  const intDigits = intPart.replace(/^0+(?=\d)/, '');
  const cents = BigInt(intDigits + frac.padEnd(2, '0'));
  if (cents < limits.minCents) {
    return { ok: false, error: 'Tutar sıfırdan büyük olmalı.' };
  }
  if (cents > limits.maxCents) return { ok: false, error: 'Yazılan tutar çok büyük.' };
  return { ok: true, value: centsToDecimal(cents), cents };
}

/** Kuruşu sunucuya gidecek noktalı metne çevirir: 125050n -> "1250.50". */
export function centsToDecimal(cents: bigint): string {
  const negative = cents < 0n;
  const abs = negative ? -cents : cents;
  const frac = (abs % 100n).toString().padStart(2, '0');
  return `${negative ? '-' : ''}${abs / 100n}.${frac}`;
}

/**
 * Sunucu tutarını ("1250.50", 1250.5, "-3") kuruşa çevirir. Kuruştan ince ya da anlaşılamayan değerde null döner
 * (karşılaştırma yapılamaz; çağıran "bilinmiyor" sayar).
 */
export function amountToCents(value: number | string | null | undefined): bigint | null {
  if (value === null || value === undefined) return null;
  const text = typeof value === 'number' ? value.toFixed(2) : value.trim();
  const m = /^(-)?(\d+)(?:\.(\d+))?$/.exec(text);
  if (!m) return null;
  const frac = m[3] ?? '';
  if (frac.length > 2 && /[1-9]/.test(frac.slice(2))) return null;
  const cents = BigInt(m[2]! + frac.slice(0, 2).padEnd(2, '0'));
  return m[1] ? -cents : cents;
}

/** Kuruş toplamı. */
export function sumCents(values: (number | string)[]): bigint {
  return values.reduce<bigint>((total, v) => total + (amountToCents(v) ?? 0n), 0n);
}
