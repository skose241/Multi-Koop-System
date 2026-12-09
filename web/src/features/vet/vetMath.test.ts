import { turkeyNowWall, turkeyWallToIso, isoToTurkeyWall } from '../../lib/turkeyTime';
import { earTagError, normalizeEarTag, previewLineCents, priceToText } from './vetMath';

describe('satır tutarı önizlemesi (sunucu Money.LineAmount ile aynı kural)', () => {
  it.each([
    ['2', '150', 30000n],
    ['1.5', '10.1', 1515n],
    ['0.333', '10', 333n],
    ['0.001', '4', 0n],
    ['0.001', '5.0000', 1n],
    ['0.5', '0.01', 1n], // 0,005 -> yarım yukarı
    ['3', '0.3333', 100n],
    ['100000', '1000000', 10_000_000_000_000n],
  ])('%s x %s = %s kuruş', (q, p, cents) => {
    expect(previewLineCents(q, p)).toBe(cents);
  });

  it('geçersiz girişte null', () => {
    expect(previewLineCents('', '1')).toBeNull();
    expect(previewLineCents('1.2345', '1')).toBeNull();
    expect(previewLineCents('1', '1.23456')).toBeNull();
  });
});

describe('priceToText', () => {
  it('sunucu değerini Türkçe giriş metnine çevirir', () => {
    expect(priceToText('150.5000')).toBe('150,5');
    expect(priceToText(150)).toBe('150');
    expect(priceToText('0.0125')).toBe('0,0125');
    expect(priceToText(null)).toBe('');
  });
});

describe('küpe numarası', () => {
  it('normalize eder ve biçimi denetler', () => {
    expect(normalizeEarTag(' tr 12-34 ')).toBe('TR12-34');
    expect(earTagError('tr 12-34')).toBeNull();
    expect(earTagError('')).toMatch(/zorunlu/);
    expect(earTagError('ab')).toMatch(/4-20/);
    expect(earTagError('TR_1234')).toMatch(/yalnızca harf/);
  });
});

describe('Türkiye duvar saati', () => {
  it('duvar saatini UTC anına çevirir ve geri döner (kış: UTC+3)', () => {
    expect(turkeyWallToIso('2026-12-09 10:30')).toBe('2026-12-09T07:30:00.000Z');
    expect(isoToTurkeyWall('2026-12-09T07:30:00.000Z')).toBe('2026-12-09 10:30');
    expect(turkeyNowWall(new Date('2026-12-08T22:30:00Z'))).toBe('2026-12-09 01:30');
  });
});
