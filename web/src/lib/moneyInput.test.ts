import { parseMoney, prettyMoney } from './moneyInput';

const AMOUNT = { maxDecimals: 2, min: 0.01 };
const PRICE = { maxDecimals: 4, min: 0 };

describe('parseMoney (Türkçe biçim)', () => {
  it.each([
    ['1.500', '1500'],
    ['1.234,56', '1234.56'],
    ['400,5', '400.5'],
    ['1234,56', '1234.56'],
    ['12.345.678,9', '12345678.9'],
    ['0,5', '0.5'],
    ['007', '7'],
  ])('%s -> %s', (input, expected) => {
    expect(parseMoney(input, AMOUNT)).toEqual({ ok: true, value: expected });
  });

  it('fiyatta 4 ondalık kabul edilir', () => {
    expect(parseMoney('1,2345', PRICE)).toEqual({ ok: true, value: '1.2345' });
  });

  it.each([
    ['1,234', 'ondalık'], // tutarda 3 ondalık
    ['1,2,3', 'virgül'],
    ['12a', 'rakam'],
    ['1.5', 'Biçim'], // belirsiz: binlik mi ondalık mı
    ['1234.56', 'Biçim'],
    ['', 'girin'],
    ['0', 'En az'],
  ])('tutarda "%s" hata verir', (input, fragment) => {
    const r = parseMoney(input, AMOUNT);
    expect(r.ok).toBe(false);
    if (!r.ok) expect(r.error).toContain(fragment);
  });

  it('fiyatta 4 ondalığı aşan giriş hata verir', () => {
    expect(parseMoney('1,23456', PRICE).ok).toBe(false);
  });

  it('gösterimde binlik ayracı kullanılır', () => {
    expect(prettyMoney('1234,5', AMOUNT)).toBe('1.234,5');
    expect(prettyMoney('1500', AMOUNT)).toBe('1.500');
    expect(prettyMoney('abc', AMOUNT)).toBe('abc');
  });
});
