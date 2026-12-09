import { http, HttpResponse } from 'msw';
import { accessTokenStore } from './session';
import { apiDownload, parseContentDispositionFilename } from './client';
import { ApiError } from './errors';
import { API_URL, server } from '../test/server';
import { tokens } from '../test/session';

describe('parseContentDispositionFilename', () => {
  it('filename* (UTF-8) öncelikli', () => {
    expect(
      parseContentDispositionFilename(
        `attachment; filename="x.xlsx"; filename*=UTF-8''s%C3%BCt-mutabakat.xlsx`,
      ),
    ).toBe('süt-mutabakat.xlsx');
  });
  it('düz filename', () => {
    expect(parseContentDispositionFilename('attachment; filename="rapor 1.xlsx"')).toBe(
      'rapor 1.xlsx',
    );
    expect(parseContentDispositionFilename('attachment; filename=rapor.xlsx')).toBe('rapor.xlsx');
  });
  it('başlık yoksa null', () => {
    expect(parseContentDispositionFilename(null)).toBeNull();
    expect(parseContentDispositionFilename('attachment')).toBeNull();
  });
});

describe('apiDownload (ham fetch)', () => {
  it('Authorization ile blob ve dosya adını döner', async () => {
    accessTokenStore.set('tok');
    let auth: string | null = null;
    server.use(
      http.post(`${API_URL}/api/dosya`, ({ request }) => {
        auth = request.headers.get('Authorization');
        return new HttpResponse(new Uint8Array([80, 75, 3, 4]), {
          headers: {
            'Content-Type': 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
            'Content-Disposition': 'attachment; filename="a.xlsx"',
          },
        });
      }),
    );
    const file = await apiDownload('/api/dosya', { method: 'POST' });
    expect(auth).toBe('Bearer tok');
    expect(file.filename).toBe('a.xlsx');
    expect(file.blob.size).toBe(4);
  });

  it('401 alınca refresh edip yeni token ile tekrar dener', async () => {
    accessTokenStore.set('eski');
    server.use(
      http.post(`${API_URL}/api/auth/refresh`, () => HttpResponse.json(tokens('yeni'))),
      http.post(`${API_URL}/api/dosya`, ({ request }) =>
        request.headers.get('Authorization') === 'Bearer yeni'
          ? new HttpResponse('x', {
              headers: { 'Content-Disposition': 'attachment; filename=b.xlsx' },
            })
          : HttpResponse.json({ status: 401, title: 'x', code: 'unauthorized' }, { status: 401 }),
      ),
    );
    const file = await apiDownload('/api/dosya', { method: 'POST' });
    expect(file.filename).toBe('b.xlsx');
  });

  it('hata yanıtını ApiError olarak fırlatır', async () => {
    accessTokenStore.set('tok');
    server.use(
      http.post(`${API_URL}/api/dosya`, () =>
        HttpResponse.json({ status: 403, title: 'Yasak', code: 'forbidden' }, { status: 403 }),
      ),
    );
    await expect(apiDownload('/api/dosya', { method: 'POST' })).rejects.toBeInstanceOf(ApiError);
  });
});

describe('parseContentDispositionFilename güvenliği', () => {
  it('yol ayraçlarını ve kontrol karakterlerini atar', () => {
    expect(parseContentDispositionFilename('attachment; filename="..\\..\\evil/rapor.xlsx"')).toBe(
      'rapor.xlsx',
    );
    expect(
      parseContentDispositionFilename(`attachment; filename*=UTF-8''a%0Ab%2F..%2Fc.xlsx`),
    ).toBe('c.xlsx');
    expect(parseContentDispositionFilename(`attachment; filename*=UTF-8''x%00y.xlsx`)).toBe(
      'xy.xlsx',
    );
  });

  it('yalnızca yoldan oluşan ya da boş ad null döner', () => {
    expect(parseContentDispositionFilename('attachment; filename="../"')).toBeNull();
    expect(parseContentDispositionFilename('attachment; filename=".."')).toBeNull();
  });

  it('beklenen uzantı yoksa null döner (çağıran varsayılan ada düşer)', () => {
    expect(parseContentDispositionFilename('attachment; filename="a.exe"', '.xlsx')).toBeNull();
    expect(parseContentDispositionFilename('attachment; filename="a.XLSX"', '.xlsx')).toBe(
      'a.XLSX',
    );
  });
});
