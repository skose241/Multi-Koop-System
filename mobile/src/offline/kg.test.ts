import {
  isAmbiguousDot,
  gramsToKg,
  kgLabel,
  kgToInputText,
  normalizeDecimal,
  parseKgInput,
  sumGrams,
  toGrams,
} from './kg';

describe('parseKgInput', () => {
  it('virgül ve nokta kabul eder, kanonik metin üretir', () => {
    expect(parseKgInput('12,5')).toEqual({ ok: true, value: '12.5', grams: 12500 });
    expect(parseKgInput('12.50')).toEqual({ ok: true, value: '12.5', grams: 12500 });
    expect(parseKgInput(' 7 ')).toEqual({ ok: true, value: '7', grams: 7000 });
    expect(parseKgInput(',5')).toEqual({ ok: true, value: '0.5', grams: 500 });
    expect(parseKgInput('0,001')).toEqual({ ok: true, value: '0.001', grams: 1 });
    expect(parseKgInput('12.')).toEqual({ ok: true, value: '12', grams: 12000 });
  });

  it('en çok 3 ondalık; sıfır, boş ve bozuk girişi reddeder', () => {
    expect(parseKgInput('1,2345')).toEqual({ ok: false, reason: 'decimals' });
    expect(parseKgInput('0')).toEqual({ ok: false, reason: 'zero' });
    expect(parseKgInput('0,000')).toEqual({ ok: false, reason: 'zero' });
    expect(parseKgInput('')).toEqual({ ok: false, reason: 'empty' });
    expect(parseKgInput('abc')).toEqual({ ok: false, reason: 'format' });
    expect(parseKgInput('1,2,3')).toEqual({ ok: false, reason: 'format' });
    expect(parseKgInput('-5')).toEqual({ ok: false, reason: 'format' });
    expect(parseKgInput('.')).toEqual({ ok: false, reason: 'format' });
  });
});

describe('gram hesabı', () => {
  it('kayan nokta hatası yok: 0,1 + 0,2 = 0,3', () => {
    expect(gramsToKg(sumGrams(['0.1', '0.2']))).toBe('0.3');
    expect(gramsToKg(sumGrams(['12.345', '0.001', '7']))).toBe('19.346');
  });

  it('normalizeDecimal sunucu değerlerini kanonikleştirir', () => {
    expect(normalizeDecimal('12.500')).toBe('12.5');
    expect(normalizeDecimal(12.5)).toBe('12.5');
    expect(normalizeDecimal(30)).toBe('30');
    expect(normalizeDecimal('2000.00')).toBe('2000');
    expect(normalizeDecimal(0.1 + 0.2)).toBe('0.3');
  });

  it('toGrams / gramsToKg tersinir; gösterim Türkçe', () => {
    expect(toGrams('12.345')).toBe(12345);
    expect(gramsToKg(12345)).toBe('12.345');
    expect(gramsToKg(0)).toBe('0');
    expect(kgToInputText('12.5')).toBe('12,5');
    expect(kgLabel('1234.5')).toBe('1.234,5 kg');
  });

  it('JSON sayısına çevrilince metinle aynı kalır (gönderimde Number(kg))', () => {
    for (const v of ['12.5', '0.001', '1999.999', '7', '0.3']) {
      expect(String(Number(v))).toBe(v);
    }
  });
});

describe('isAmbiguousDot', () => {
  it('tek nokta + tam 3 hane belirsizdir; diğerleri değildir', () => {
    for (const t of ['1.250', '12.500', ' 1.250 ', '123.456']) expect(isAmbiguousDot(t)).toBe(true);
    for (const t of ['12.5', '1,250', '1250', '12', '1.25', '1.2500', '1.250.000', '']) {
      expect(isAmbiguousDot(t)).toBe(false);
    }
  });
});
