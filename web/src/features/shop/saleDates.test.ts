import { saleDateBounds } from './saleDates';

describe('saleDateBounds', () => {
  const now = new Date('2026-12-12T10:00:00Z');
  it('kasiyer: bugün-2 .. bugün', () => {
    expect(saleDateBounds(false, '2026-11-15', now)).toEqual({
      min: '2026-12-10',
      max: '2026-12-12',
    });
  });
  it('muhasebe: açık dönem başı .. bugün', () => {
    expect(saleDateBounds(true, '2026-11-15', now)).toEqual({
      min: '2026-11-15',
      max: '2026-12-12',
    });
  });
  it('muhasebe, açık dönem bilinmiyorsa alt sınır yok; gelecek yine yok', () => {
    expect(saleDateBounds(true, null, now)).toEqual({ min: null, max: '2026-12-12' });
  });
  it('Türkiye gece yarısı sonrası gün bir ileri gider', () => {
    expect(saleDateBounds(false, null, new Date('2026-12-12T21:30:00Z')).max).toBe('2026-12-13');
  });
});
