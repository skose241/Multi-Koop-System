import {
  formatDecimal,
  formatKg,
  formatMoney,
  formatQuantity,
  formatUnitPrice,
  toNumber,
} from './format';

describe('Türkçe sayı biçimi (Intl kullanmadan)', () => {
  it('para: binlik nokta, ondalık virgül, ₺', () => {
    expect(formatMoney(1234.5)).toBe('1.234,50 ₺');
    expect(formatMoney('1234.5')).toBe('1.234,50 ₺');
    expect(formatMoney(0)).toBe('0,00 ₺');
    expect(formatMoney(1234567.891)).toBe('1.234.567,89 ₺');
    expect(formatMoney(999.999)).toBe('1.000,00 ₺');
    expect(formatMoney(12)).toBe('12,00 ₺');
  });

  it('negatif sayılar eksi ile; -0 ve yuvarlanınca sıfır olan değer işaretsiz', () => {
    expect(formatMoney(-1234.5)).toBe('-1.234,50 ₺');
    expect(formatMoney(-0.004)).toBe('0,00 ₺');
    expect(formatMoney(-0)).toBe('0,00 ₺');
  });

  it('miktar: en çok 3 ondalık, gereksiz sıfır yok', () => {
    expect(formatQuantity(12.5)).toBe('12,5');
    expect(formatQuantity('12.500')).toBe('12,5');
    expect(formatQuantity(1000)).toBe('1.000');
    expect(formatQuantity(0.125)).toBe('0,125');
    expect(formatKg(12.5)).toBe('12,5 kg');
  });

  it('birim fiyat: en az 2, en çok 4 ondalık', () => {
    expect(formatUnitPrice(15.2)).toBe('15,20 ₺');
    expect(formatUnitPrice('15.2575')).toBe('15,2575 ₺');
    expect(formatUnitPrice(15.25)).toBe('15,25 ₺');
  });

  it('API sayıları number | string gelebilir; geçersiz/boş değer "-" olur (0 değil)', () => {
    expect(toNumber('42.5')).toBe(42.5);
    expect(formatMoney(null)).toBe('-');
    expect(formatMoney(undefined)).toBe('-');
    expect(formatQuantity('abc')).toBe('-');
    expect(formatKg(null)).toBe('-');
    expect(formatDecimal('', 0, 2)).toBe('-');
  });
});
