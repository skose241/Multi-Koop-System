import {
  ADVANCE_LIMITS,
  SALE_LIMITS,
  amountToCents,
  centsToDecimal,
  parseMoneyInput,
  sumCents,
} from './money';

const parse = (text: string, limits = ADVANCE_LIMITS) => parseMoneyInput(text, limits);

describe('parseMoneyInput', () => {
  it.each([
    ['1250', '1250.00', 125000n],
    ['1.250', '1250.00', 125000n],
    ['1.250,5', '1250.50', 125050n],
    ['1.250,50', '1250.50', 125050n],
    ['12,05', '12.05', 1205n],
    ['0,01', '0.01', 1n],
    ['1.234.567,89', '1234567.89', 123456789n],
    ['007', '7.00', 700n],
    [' 250 ', '250.00', 25000n],
    ['12.5', '12.50', 1250n],
    ['1250.50', '1250.50', 125050n],
    ['1.25', '1.25', 125n],
    ['0.5', '0.50', 50n],
    ['12.500', '12500.00', 1250000n],
    ['1.000', '1000.00', 100000n],
  ])('"%s" -> %s', (text, value, cents) => {
    expect(parse(text)).toEqual({ ok: true, value, cents });
  });

  it('kayan noktalı hata yapmaz: 0,1 + 0,2 ve büyük tutarlar kuruşu korur', () => {
    expect(parse('0,10')).toMatchObject({ cents: 10n });
    expect(parse('99.999.999,99')).toMatchObject({ value: '99999999.99' });
  });

  it.each([
    '1.250.50',
    '12.345.6',
    '12,3,4',
    '1.2.3',
    '1,234.56',
    '1.2345',
    ',5',
    '5,',
    'abc',
    '1e3',
    '-5',
    '12 50',
  ])('belirsiz ya da bozuk giriş "%s" sessizce çevrilmez, hata verir', (text) => {
    expect(parse(text).ok).toBe(false);
  });

  it('boş, sıfır ve fazla ondalık reddedilir', () => {
    expect(parse('')).toMatchObject({ ok: false, error: 'Tutarı yazın.' });
    expect(parse('0')).toMatchObject({ ok: false });
    expect(parse('0,00')).toMatchObject({ ok: false });
    expect(parse('5,123')).toMatchObject({
      ok: false,
      error: 'En fazla 2 basamak kuruş yazılabilir.',
    });
  });

  it('virgülsüz tek nokta + 1-2 hane ondalıktır; nokta + 3 hane binliktir; karışık giriş hata verir', () => {
    expect(parse('12.5')).toMatchObject({ ok: true, value: '12.50' });
    expect(parse('1.250')).toMatchObject({ ok: true, value: '1250.00' });
    const r = parse('1.250.50');
    expect(r.ok).toBe(false);
    if (!r.ok) expect(r.error).toContain('virgül');
  });

  it('üst sınırı aşan tutar reddedilir; sınırın kendisi geçerlidir', () => {
    expect(parse('1.000.000,00', SALE_LIMITS).ok).toBe(true);
    expect(parse('1.000.000,01', SALE_LIMITS)).toMatchObject({ ok: false });
  });
});

describe('kuruş yardımcıları', () => {
  it('amountToCents sayı ve metni aynı çevirir; kuruştan ince değeri bilinmiyor sayar', () => {
    expect(amountToCents('1250.5')).toBe(125050n);
    expect(amountToCents(1250.5)).toBe(125050n);
    expect(amountToCents('-3')).toBe(-300n);
    expect(amountToCents('10.000')).toBe(1000n);
    expect(amountToCents('10.001')).toBeNull();
    expect(amountToCents('abc')).toBeNull();
    expect(amountToCents(null)).toBeNull();
  });

  it('sumCents kayan nokta hatası yapmaz', () => {
    expect(centsToDecimal(sumCents(['0.10', '0.20']))).toBe('0.30');
    expect(centsToDecimal(sumCents(['320.50', 1000.25]))).toBe('1320.75');
  });

  it('centsToDecimal', () => {
    expect(centsToDecimal(5n)).toBe('0.05');
    expect(centsToDecimal(-125050n)).toBe('-1250.50');
  });
});
