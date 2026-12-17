import {
  clipToDay,
  endIso,
  fieldToGapHours,
  formatRange,
  gapToField,
  hoursToMinutes,
  splitIso,
  startOfWeek,
  wallToIso,
} from './time';

describe('Türkiye saati', () => {
  it('duvar saati UTC+3 olarak gönderilir, tarayıcı dilimine bağlı değildir', () => {
    expect(wallToIso('2026-12-20', '14:00')).toBe('2026-12-20T11:00:00.000Z');
    expect(wallToIso('2026-12-20', '00:30')).toBe('2026-12-19T21:30:00.000Z');
    expect(splitIso('2026-12-19T21:30:00Z')).toEqual({ date: '2026-12-20', time: '00:30' });
  });

  it('bitiş gece yarısını aşabilir', () => {
    expect(endIso('2026-12-20', '23:00', 180)).toBe('2026-12-20T23:00:00.000Z');
    expect(formatRange(wallToIso('2026-12-20', '23:00'), endIso('2026-12-20', '23:00', 180))).toBe(
      '20.12.2026 23:00 - 21.12.2026 02:00',
    );
    expect(formatRange(wallToIso('2026-12-20', '14:00'), endIso('2026-12-20', '14:00', 90))).toBe(
      '20.12.2026 14:00 - 15:30',
    );
  });

  it('hafta başı pazartesidir', () => {
    expect(startOfWeek('2026-12-20')).toBe('2026-12-14'); // pazar
    expect(startOfWeek('2026-12-14')).toBe('2026-12-14');
  });
});

describe('clipToDay: gece yarısını aşan iş', () => {
  const start = wallToIso('2026-12-20', '22:00');
  const end = endIso('2026-12-20', '22:00', 240); // 21.12 02:00

  it('ilk günde akşamdan gece yarısına kadar, devam eder', () => {
    const seg = clipToDay(start, end, '2026-12-20')!;
    expect(seg.leftPct).toBeCloseTo((22 / 24) * 100);
    expect(seg.widthPct).toBeCloseTo((2 / 24) * 100);
    expect(seg.continuesAfter).toBe(true);
    expect(seg.continuesBefore).toBe(false);
  });

  it('ertesi günde gece yarısından bitişe kadar görünür', () => {
    const seg = clipToDay(start, end, '2026-12-21')!;
    expect(seg.leftPct).toBe(0);
    expect(seg.widthPct).toBeCloseTo((2 / 24) * 100);
    expect(seg.continuesBefore).toBe(true);
    expect(seg.continuesAfter).toBe(false);
  });

  it('kesişmeyen günde görünmez; bitişi tam gece yarısı olan iş ertesi güne taşmaz', () => {
    expect(clipToDay(start, end, '2026-12-19')).toBeNull();
    expect(clipToDay(start, end, '2026-12-22')).toBeNull();
    const exact = endIso('2026-12-20', '22:00', 120); // 21.12 00:00
    expect(clipToDay(start, exact, '2026-12-21')).toBeNull();
  });
});

describe('Süre ve ara süresi dönüşümleri', () => {
  it('sunucunun saat değeri tam sayı dakikaya çevrilir', () => {
    expect(hoursToMinutes('2.50')).toBe(150);
    expect(hoursToMinutes(4)).toBe(240);
    expect(hoursToMinutes('0.5')).toBe(30);
    expect(hoursToMinutes(null)).toBe(0);
  });

  it('ara süresi: 24 saatin katı gün olarak gösterilir, değilse saat olarak korunur', () => {
    expect(gapToField(240)).toEqual({ value: 10, unit: 'day' });
    expect(gapToField(36)).toEqual({ value: 36, unit: 'hour' });
    expect(gapToField(0)).toEqual({ value: 0, unit: 'hour' });
    expect(fieldToGapHours(10, 'day')).toBe(240);
    expect(fieldToGapHours(36, 'hour')).toBe(36);
  });
});
