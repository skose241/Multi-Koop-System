import { foldTr, matchesQuery } from './search';

describe('Türkçe arama', () => {
  it('İ/ı/I/i ve ş/ğ/ü/ö/ç harf duyarsızdır', () => {
    expect(foldTr('IŞIK')).toBe(foldTr('ışık'));
    expect(foldTr('İbrahim')).toBe('ibrahim');
    expect(matchesQuery('1002', 'Işık Şahin', 'isik sahin')).toBe(true);
    expect(matchesQuery('1002', 'Işık Şahin', 'IŞIK')).toBe(true);
    expect(matchesQuery('1004', 'İbrahim Gül', 'ibrahim gul')).toBe(true);
    expect(matchesQuery('1004', 'İbrahim Gül', 'IBRAHIM')).toBe(true);
    expect(matchesQuery('1003', 'Çiğdem Öztürk', 'cigdem ozturk')).toBe(true);
    expect(matchesQuery('1003', 'Çiğdem Öztürk', 'ÇİĞDEM')).toBe(true);
  });

  it('üye no ile bulur; sözcüklerin hepsi eşleşmeli; boş arama hepsini getirir', () => {
    expect(matchesQuery('1002', 'Işık Şahin', '1002')).toBe(true);
    expect(matchesQuery('1002', 'Işık Şahin', 'isik 9999')).toBe(false);
    expect(matchesQuery('1002', 'Işık Şahin', '   ')).toBe(true);
    expect(matchesQuery('1002', 'Işık Şahin', 'mehmet')).toBe(false);
  });
});
