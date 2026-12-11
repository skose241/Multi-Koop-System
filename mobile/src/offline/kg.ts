/**
 * Kg değerleri METİN olarak saklanır ve tamsayı gram ile işlenir; kayan nokta hesabı yapılmaz.
 */
export type KgParse =
  | { ok: true; value: string; grams: number }
  | { ok: false; reason: 'empty' | 'format' | 'decimals' | 'zero' };

/** Kullanıcı girişi: virgül ve nokta kabul, en çok 3 ondalık, sıfırdan büyük. "12,50" -> "12.5". */
export function parseKgInput(text: string): KgParse {
  const t = text.trim().replace(/\s+/g, '').replace(',', '.');
  if (t === '') return { ok: false, reason: 'empty' };
  const m = /^(\d*)(?:\.(\d*))?$/.exec(t);
  if (!m || (m[1] === '' && !m[2])) return { ok: false, reason: 'format' };
  const int = m[1] ?? '';
  const frac = m[2] ?? '';
  if (int.length > 7) return { ok: false, reason: 'format' };
  if (frac.length > 3) return { ok: false, reason: 'decimals' };
  const grams = Number(int || '0') * 1000 + Number(frac.padEnd(3, '0'));
  if (grams <= 0) return { ok: false, reason: 'zero' };
  return { ok: true, value: gramsToKg(grams), grams };
}

/**
 * "1.250" gibi girdi: tek nokta + tam 3 hane. Türkçede binlik ayracı da olabilir (1250 kg), ondalık da (1,25 kg).
 * Virgüllü ("1,250") ya da başka biçimler belirsiz değildir.
 */
export function isAmbiguousDot(text: string): boolean {
  return /^\d{1,3}\.\d{3}$/.test(text.trim().replace(/\s+/g, ''));
}

/** Sunucudan gelen `number | string` değerini kanonik ondalık metne çevirir ("12.500" -> "12.5"). */
export function normalizeDecimal(value: number | string): string {
  let s =
    typeof value === 'number'
      ? Number.isInteger(value)
        ? String(value)
        : value.toFixed(3)
      : value.trim();
  if (/e/i.test(s)) s = Number(s).toFixed(3);
  const m = /^(-?\d+)(?:\.(\d+))?$/.exec(s);
  if (!m) return '0';
  const frac = (m[2] ?? '').replace(/0+$/, '');
  return `${m[1]}${frac ? `.${frac}` : ''}`;
}

/** Kanonik metin -> tamsayı gram (3 ondalıktan sonrası atılır). */
export function toGrams(value: string): number {
  const m = /^(-?\d+)(?:\.(\d+))?$/.exec(value.trim());
  if (!m) return 0;
  const sign = m[1]!.startsWith('-') ? -1 : 1;
  return sign * (Math.abs(Number(m[1])) * 1000 + Number((m[2] ?? '').slice(0, 3).padEnd(3, '0')));
}

export function gramsToKg(grams: number): string {
  const sign = grams < 0 ? '-' : '';
  const abs = Math.abs(Math.trunc(grams));
  const frac = String(abs % 1000)
    .padStart(3, '0')
    .replace(/0+$/, '');
  return `${sign}${Math.floor(abs / 1000)}${frac ? `.${frac}` : ''}`;
}

export function sumGrams(values: string[]): number {
  return values.reduce((total, v) => total + toGrams(v), 0);
}

/** Giriş alanında gösterilen metin: "12.5" -> "12,5". */
export function kgToInputText(value: string): string {
  return value.replace('.', ',');
}

/** Kullanıcıya gösterilen kg: "12.5" -> "12,5 kg". */
export function kgLabel(value: string): string {
  const [int = '0', frac] = value.split('.');
  const grouped = int.replace(/\B(?=(\d{3})+(?!\d))/g, '.');
  return `${grouped}${frac ? `,${frac}` : ''} kg`;
}
