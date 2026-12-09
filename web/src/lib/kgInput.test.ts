import { parseKg } from './kgInput';

describe('parseKg (Türkçe kg girişi)', () => {
  it.each([
    ['23,5', '23.5'],
    ['1.234,567', '1234.567'],
    ['0,001', '0.001'],
    ['40', '40'],
    [' 12,25 ', '12.25'],
  ])('"%s" -> "%s"', (input, expected) => {
    expect(parseKg(input)).toEqual({ ok: true, value: expected });
  });

  it('en çok 3 ondalık basamağa izin verir', () => {
    const r = parseKg('1,2345');
    expect(r.ok).toBe(false);
    if (!r.ok) expect(r.error).toContain('3 ondalık');
  });

  it('boş girişte kg mesajı verir', () => {
    expect(parseKg('')).toEqual({ ok: false, error: 'Miktarı (kg) girin.' });
  });

  it.each(['1.23', '12.34,5', '1,2,3', 'abc', '1e3', '-5', '1,5kg'])(
    'belirsiz giriş "%s" reddedilir (sessizce yuvarlanmaz)',
    (input) => {
      expect(parseKg(input).ok).toBe(false);
    },
  );

  it('sıfır ve sıfıra yuvarlanan değerler reddedilir', () => {
    expect(parseKg('0').ok).toBe(false);
    expect(parseKg('0,000').ok).toBe(false);
  });
});
