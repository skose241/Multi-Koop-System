import {
  addDays,
  addMonths,
  daysBetween,
  formatTurkeyDate,
  formatTurkeyDateTime,
  formatTurkeyTime,
  monthBounds,
  monthLabel,
  turkeyMonth,
  turkeyToday,
} from './turkeyTime';

describe('Türkiye saati (UTC+3)', () => {
  it('gece yarısı sınırı: 20:59 UTC hâlâ aynı gün, 21:00 UTC ertesi gün', () => {
    expect(turkeyToday(new Date('2026-12-10T20:59:59Z'))).toBe('2026-12-10');
    expect(turkeyToday(new Date('2026-12-10T21:00:00Z'))).toBe('2026-12-11');
  });

  it('ay ve yıl sonu sınırı Türkiye saatine göre', () => {
    expect(turkeyToday(new Date('2026-12-31T21:30:00Z'))).toBe('2027-01-01');
    expect(turkeyMonth(new Date('2026-11-30T21:00:00Z'))).toBe('2026-12');
    expect(turkeyMonth(new Date('2026-11-30T20:59:00Z'))).toBe('2026-11');
  });

  it('telefonun saat dilimi farklı olsa da sonuç aynıdır', () => {
    const original = process.env.TZ;
    try {
      for (const tz of ['America/Los_Angeles', 'Pacific/Auckland', 'UTC', 'Europe/Istanbul']) {
        process.env.TZ = tz;
        expect(turkeyToday(new Date('2026-12-10T21:00:00Z'))).toBe('2026-12-11');
        expect(turkeyToday(new Date('2026-12-10T20:59:00Z'))).toBe('2026-12-10');
        expect(formatTurkeyDateTime('2026-12-10T21:05:00Z')).toBe('11.12.2026 00:05');
      }
    } finally {
      if (original === undefined) delete process.env.TZ;
      else process.env.TZ = original;
    }
  });

  it('tarih ve saat biçimleri', () => {
    expect(formatTurkeyDate('2026-12-09')).toBe('09.12.2026'); // takvim günü olduğu gibi
    expect(formatTurkeyDate('2026-12-09T22:00:00Z')).toBe('10.12.2026'); // an: Türkiye'deki günü
    expect(formatTurkeyDateTime('2026-12-09T08:30:00+00:00')).toBe('09.12.2026 11:30');
    expect(formatTurkeyTime(new Date('2026-12-09T08:05:00Z'))).toBe('11:05');
    expect(formatTurkeyDate(null)).toBe('-');
    expect(formatTurkeyDate('geçersiz')).toBe('-');
  });

  it('ay sınırları ve takvim aritmetiği (artık yıl, yıl geçişi)', () => {
    expect(monthBounds('2028-02')).toEqual({ first: '2028-02-01', last: '2028-02-29' });
    expect(monthBounds('2027-02')).toEqual({ first: '2027-02-01', last: '2027-02-28' });
    expect(monthBounds('2026-12')).toEqual({ first: '2026-12-01', last: '2026-12-31' });
    expect(addMonths('2026-12', 1)).toBe('2027-01');
    expect(addMonths('2027-01', -1)).toBe('2026-12');
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01');
    expect(addDays('2026-03-01', -1)).toBe('2026-02-28');
    expect(daysBetween('2026-12-01', '2026-12-31')).toBe(30);
    expect(monthLabel('2026-12')).toBe('Aralık 2026');
  });
});
