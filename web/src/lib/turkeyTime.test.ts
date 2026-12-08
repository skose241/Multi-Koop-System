import dayjs from 'dayjs';
import { formatDate, formatDateTime } from './format';
import { isBeforeTurkeyToday, isTodayOrBeforeInTurkey, turkeyToday } from './turkeyTime';

const env = (globalThis as unknown as { process: { env: Record<string, string | undefined> } })
  .process.env;

// 08.12.2026 22:30 UTC = 09.12.2026 01:30 Türkiye
const NOW = new Date('2026-12-08T22:30:00Z');

describe.each(['UTC', 'America/Los_Angeles', 'Pacific/Auckland', 'Europe/Istanbul'])(
  'Türkiye günü (tarayıcı dilimi %s)',
  (tz) => {
    const original = env.TZ;
    beforeAll(() => {
      env.TZ = tz;
    });
    afterAll(() => {
      if (original === undefined) delete env.TZ;
      else env.TZ = original;
    });

    it('bugün Türkiye saatine göre hesaplanır', () => {
      expect(turkeyToday(NOW)).toBe('2026-12-09');
    });

    it('yeni fiyat en erken Türkiye yarını: bugün kapalı, yarın açık', () => {
      expect(isTodayOrBeforeInTurkey(dayjs('2026-12-09'), NOW)).toBe(true);
      expect(isTodayOrBeforeInTurkey(dayjs('2026-12-10'), NOW)).toBe(false);
    });

    it('dönem sonu geçti mi Türkiye gününe göre', () => {
      expect(isBeforeTurkeyToday('2026-12-08', NOW)).toBe(true);
      expect(isBeforeTurkeyToday('2026-12-09', NOW)).toBe(false);
    });

    it('anlar Türkiye saatinde, takvim günleri olduğu gibi gösterilir', () => {
      expect(formatDate('2026-12-08T22:30:00Z')).toBe('09.12.2026');
      expect(formatDateTime('2026-12-08T22:30:00Z')).toBe('09.12.2026 01:30');
      expect(formatDate('2026-12-08')).toBe('08.12.2026');
    });
  },
);
