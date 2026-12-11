import {
  clockIssue,
  allowedDays,
  computeOffset,
  correctedToday,
  defaultSession,
  isDayAllowed,
  safeMeasuredAt,
} from './clock';

describe('saat düzeltmesi', () => {
  it('saat farkı sunucu - telefon (istek ortası)', () => {
    // Telefon 10:00:00'da istedi, 10:00:02'de aldı; sunucu 11:00:01 dedi -> telefon 1 saat geride.
    const t0 = Date.parse('2026-12-10T10:00:00Z');
    const off = computeOffset('2026-12-10T11:00:01Z', t0, t0 + 2000);
    expect(off).toBe(3_600_000);
    expect(computeOffset('bozuk', t0, t0)).toBe(0);
  });

  it('"bugün" düzeltilmiş saatle hesaplanır (Türkiye UTC+3)', () => {
    // Telefon 20:30Z (Türkiye 23:30, 10 Aralık) ama gerçek saat 21:10Z (Türkiye 00:10, 11 Aralık).
    const phone = Date.parse('2026-12-10T20:30:00Z');
    expect(correctedToday(0, phone)).toBe('2026-12-10');
    expect(correctedToday(40 * 60_000, phone)).toBe('2026-12-11');
    // Telefon ileride: gerçek saat daha geri.
    expect(correctedToday(-40 * 60_000, Date.parse('2026-12-10T21:10:00Z'))).toBe('2026-12-10');
  });

  it('varsayılan sağım Türkiye saatine göre', () => {
    expect(defaultSession(new Date('2026-12-10T05:00:00Z'))).toBe('Morning'); // 08:00
    expect(defaultSession(new Date('2026-12-10T11:00:00Z'))).toBe('Evening'); // 14:00
    expect(defaultSession(new Date('2026-12-10T20:59:00Z'))).toBe('Evening'); // 23:59
    expect(defaultSession(new Date('2026-12-10T21:00:00Z'))).toBe('Morning'); // 00:00
  });

  it('en çok maxBackdateDays geri gün (2 gün sınırı)', () => {
    expect(allowedDays('2026-12-10', 2)).toEqual(['2026-12-10', '2026-12-09', '2026-12-08']);
    expect(isDayAllowed('2026-12-08', '2026-12-10', 2)).toBe(true);
    expect(isDayAllowed('2026-12-07', '2026-12-10', 2)).toBe(false);
    expect(isDayAllowed('2026-12-11', '2026-12-10', 2)).toBe(false);
    expect(allowedDays('2026-03-01', 2)).toEqual(['2026-03-01', '2026-02-28', '2026-02-27']);
  });

  it('gelecekte kalan ölçüm zamanı gönderilmez', () => {
    const now = new Date('2026-12-10T05:00:00Z');
    expect(safeMeasuredAt('2026-12-10T04:59:59Z', now)).toBe('2026-12-10T04:59:59Z');
    expect(safeMeasuredAt('2026-12-10T05:00:00Z', now)).toBe('2026-12-10T05:00:00Z');
    expect(safeMeasuredAt('2026-12-10T05:00:01Z', now)).toBeNull();
    expect(safeMeasuredAt('bozuk', now)).toBeNull();
  });
});

describe('clockIssue', () => {
  const NOW = Date.parse('2026-12-10T09:00:00Z');
  it('sunucudan 5 dakikadan fazla fark: skew; sınırda değil', () => {
    expect(clockIssue({ offsetMs: 5 * 60_000 + 1, lastSeenMs: null, phoneNowMs: NOW })).toBe(
      'skew',
    );
    expect(clockIssue({ offsetMs: -6 * 60_000, lastSeenMs: null, phoneNowMs: NOW })).toBe('skew');
    expect(clockIssue({ offsetMs: 5 * 60_000, lastSeenMs: null, phoneNowMs: NOW })).toBeNull();
  });
  it('saat son görülenden 2 dakikadan fazla geriye giderse rollback', () => {
    expect(clockIssue({ offsetMs: 0, lastSeenMs: NOW + 2 * 60_000 + 1, phoneNowMs: NOW })).toBe(
      'rollback',
    );
    expect(clockIssue({ offsetMs: 0, lastSeenMs: NOW + 2 * 60_000, phoneNowMs: NOW })).toBeNull();
    expect(clockIssue({ offsetMs: 0, lastSeenMs: NOW - 1000, phoneNowMs: NOW })).toBeNull();
  });
});
