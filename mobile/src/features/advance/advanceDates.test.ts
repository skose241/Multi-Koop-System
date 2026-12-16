import { lastPayableDay, lastPayableDayText } from './advanceDates';

describe('Son ödeme günü', () => {
  it('expiresAt günün BİTİŞİdir (ertesi gün 00:00): gösterilen gün bir önceki takvim günüdür', () => {
    // 16 Aralık 23:59 son gün; sunucu 17 Aralık 00:00'ı (Türkiye) tutar.
    expect(lastPayableDay('2026-12-17T00:00:00+03:00')).toBe('2026-12-16');
    expect(lastPayableDayText('2026-12-17T00:00:00+03:00')).toBe('16.12.2026');
  });

  it('UTC gösterimi aynı anı verir (gün Türkiye saatine göre alınır)', () => {
    expect(lastPayableDayText('2026-12-16T21:00:00Z')).toBe('16.12.2026');
  });

  it('ay ve yıl sınırında doğru gün', () => {
    expect(lastPayableDayText('2027-01-01T00:00:00+03:00')).toBe('31.12.2026');
  });

  it('boş ya da bozuk değer null', () => {
    expect(lastPayableDay(null)).toBeNull();
    expect(lastPayableDay('bozuk')).toBeNull();
  });
});
