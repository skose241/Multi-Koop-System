import { addDays, isMilkDateAllowed, milkDateBounds } from './milkDates';

// 2026-12-09 23:30 UTC = Türkiye'de 10 Aralık 02:30 (Türkiye günü UTC gününden ileride).
const NOW = new Date('2026-12-09T23:30:00Z');

describe('milkDateBounds', () => {
  it('toplayıcı: Türkiye gününe göre en çok 2 gün geri, gelecek yok', () => {
    const b = milkDateBounds(false, NOW);
    expect(b).toEqual({ min: '2026-12-08', max: '2026-12-10' });
    expect(isMilkDateAllowed('2026-12-08', b)).toBe(true);
    expect(isMilkDateAllowed('2026-12-07', b)).toBe(false);
    expect(isMilkDateAllowed('2026-12-11', b)).toBe(false);
  });

  it('muhasebe: sınırsız geri, gelecek yok', () => {
    const b = milkDateBounds(true, NOW);
    expect(b.min).toBeNull();
    expect(isMilkDateAllowed('2020-01-01', b)).toBe(true);
    expect(isMilkDateAllowed('2026-12-11', b)).toBe(false);
  });

  it('ay başında doğru gün çıkarır', () => {
    expect(addDays('2026-03-01', -2)).toBe('2026-02-27');
  });
});
