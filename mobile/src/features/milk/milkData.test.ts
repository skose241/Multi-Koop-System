import type { MilkDayDto } from '../../api/generated/model';
import { hasMilkRecord, recentDays } from './milkData';

const day = (over: Partial<MilkDayDto>): MilkDayDto => ({
  date: '2026-12-10',
  morningKg: null,
  eveningKg: null,
  totalKg: 0,
  morningRecordId: null,
  eveningRecordId: null,
  morningCorrected: false,
  eveningCorrected: false,
  amount: null,
  ...over,
});

describe('süt günlük verisi', () => {
  it('kayıt yoksa "kayıt yok" sayılır (0 kg kayıt değildir)', () => {
    expect(hasMilkRecord(day({}))).toBe(false);
    expect(hasMilkRecord(day({ morningKg: '12.5', morningRecordId: 'r1' }))).toBe(true);
  });

  it('son günler: sunucunun gün toplamı gösterilir, kaydı olmayan gün null (0 değil)', () => {
    const days = [
      day({
        date: '2026-12-09',
        totalKg: '30',
        morningKg: 12,
        eveningKg: 18,
        morningRecordId: 'a',
      }),
      day({ date: '2026-12-10', totalKg: '10', morningKg: 10, morningRecordId: 'b' }),
    ];
    const r = recentDays(days, '2026-12-10', 4);
    expect(r.map((d) => d.date)).toEqual(['2026-12-07', '2026-12-08', '2026-12-09', '2026-12-10']);
    expect(r.map((d) => d.kg)).toEqual([null, null, 30, 10]);
    expect(r[3]!.label).toBe('10.12');
  });
});
