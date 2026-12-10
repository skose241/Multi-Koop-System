import type { PriceVersionDto } from '../../api/generated/model';
import { activeVersions, stepPoints, toLineData } from './priceData';

const v = (
  id: string,
  validFrom: string,
  price: number | string,
  voided = false,
): PriceVersionDto => ({
  id,
  validFrom,
  price,
  note: null,
  createdByName: null,
  voidedAt: voided ? '2026-01-01T00:00:00Z' : null,
});

describe('fiyat grafiği verisi', () => {
  const versions = [
    v('1', '2026-10-01T00:00:00+03:00', '15.00'),
    v('2', '2026-11-01T00:00:00+03:00', 16),
    v('x', '2026-11-15T00:00:00+03:00', 99, true), // iptal: görünmez
  ];

  it('iptal edilen sürümler elenir', () => {
    expect(activeVersions(versions).map((x) => x.id)).toEqual(['1', '2']);
  });

  it('basamaklı seri: önceki fiyat yeni fiyatın gününe kadar sürer, son basamak bugüne uzar', () => {
    const pts = stepPoints(versions, new Date('2026-12-10T09:00:00Z'));
    expect(pts.map((p) => [p.day, p.price, p.isStart])).toEqual([
      ['2026-10-01', 15, true],
      ['2026-11-01', 15, false],
      ['2026-11-01', 16, true],
      ['2026-12-10', 16, false],
    ]);
  });

  it('gelecek tarihli sürüm de gösterilir; bugüne uzatma yapılmaz', () => {
    const pts = stepPoints(
      [v('1', '2026-12-01T00:00:00+03:00', 15), v('2', '2027-01-01T00:00:00+03:00', 17)],
      new Date('2026-12-10T09:00:00Z'),
    );
    expect(pts[pts.length - 1]).toMatchObject({ day: '2027-01-01', price: 17 });
  });

  it('çizgi verisi zamanla orantılı aralık verir; dikey basamağın aralığı 0; yakın etiketler elenir', () => {
    const pts = stepPoints(versions, new Date('2026-12-10T09:00:00Z'));
    const data = toLineData(pts, 360, 52);
    expect(data[0]).toMatchObject({ value: 15, spacing: 0, label: '01.10' });
    expect(data[1]!.spacing).toBeCloseTo((31 / 70) * 360, 5);
    expect(data[2]!.spacing).toBe(0);
    expect(data[2]!.label).toBe('01.11');
    expect(data.reduce((s, d) => s + d.spacing, 0)).toBeCloseTo(360, 5);
    expect(data[1]!.hideDataPoint).toBe(true);
    // Çok dar grafikte ikinci etiket çakışmasın diye atılır.
    const narrow = toLineData(pts, 40, 52);
    expect(narrow.filter((d) => d.label).length).toBe(1);
  });

  it('veri yoksa boş', () => {
    expect(toLineData([], 300)).toEqual([]);
    expect(stepPoints([])).toEqual([]);
  });
});
