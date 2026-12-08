import { http, HttpResponse } from 'msw';
import { accessTokenStore, setSessionExpiredHandler } from './session';
import { apiFetch } from './client';
import { ApiError } from './errors';
import { API_URL, server } from '../test/server';
import { tokens } from '../test/session';

describe('apiFetch oturum yönetimi', () => {
  afterEach(() => setSessionExpiredHandler(null));

  it('401 alınca bir kez refresh dener ve isteği yeni token ile tekrarlar', async () => {
    accessTokenStore.set('eski');
    let refreshCalls = 0;
    const seen: (string | null)[] = [];
    server.use(
      http.post(`${API_URL}/api/auth/refresh`, ({ request }) => {
        refreshCalls++;
        expect(request.headers.get('X-Auth-Mode')).toBe('cookie');
        return HttpResponse.json(tokens('yeni'));
      }),
      http.get(`${API_URL}/api/ornek`, ({ request }) => {
        const auth = request.headers.get('Authorization');
        seen.push(auth);
        return auth === 'Bearer yeni'
          ? HttpResponse.json({ ok: true })
          : HttpResponse.json({ status: 401, title: 'x', code: 'unauthorized' }, { status: 401 });
      }),
    );
    const result = await apiFetch<{ data: { ok: boolean } }>('/api/ornek');
    expect(result.data.ok).toBe(true);
    expect(refreshCalls).toBe(1);
    expect(seen).toEqual(['Bearer eski', 'Bearer yeni']);
    expect(accessTokenStore.get()).toBe('yeni');
  });

  it("eşzamanlı 401'lerde tek refresh isteği gönderilir", async () => {
    accessTokenStore.set('eski');
    let refreshCalls = 0;
    server.use(
      http.post(`${API_URL}/api/auth/refresh`, async () => {
        refreshCalls++;
        await new Promise((r) => setTimeout(r, 30));
        return HttpResponse.json(tokens('yeni'));
      }),
      http.get(`${API_URL}/api/ornek`, ({ request }) =>
        request.headers.get('Authorization') === 'Bearer yeni'
          ? HttpResponse.json({ ok: true })
          : HttpResponse.json({ status: 401, title: 'x', code: 'unauthorized' }, { status: 401 }),
      ),
    );
    await Promise.all([apiFetch('/api/ornek'), apiFetch('/api/ornek'), apiFetch('/api/ornek')]);
    expect(refreshCalls).toBe(1);
  });

  it('refresh de başarısızsa oturumu bitirir ve 401 hatasını fırlatır', async () => {
    accessTokenStore.set('eski');
    const expired = vi.fn();
    setSessionExpiredHandler(expired);
    server.use(
      http.post(`${API_URL}/api/auth/refresh`, () =>
        HttpResponse.json({ status: 401, title: 'x', code: 'unauthorized' }, { status: 401 }),
      ),
      http.get(`${API_URL}/api/ornek`, () =>
        HttpResponse.json({ status: 401, title: 'x', code: 'unauthorized' }, { status: 401 }),
      ),
    );
    await expect(apiFetch('/api/ornek')).rejects.toBeInstanceOf(ApiError);
    expect(expired).toHaveBeenCalledTimes(1);
    expect(accessTokenStore.get()).toBeNull();
  });

  it('giriş uçlarındaki 401 refresh denemez', async () => {
    let refreshCalls = 0;
    server.use(
      http.post(`${API_URL}/api/auth/refresh`, () => {
        refreshCalls++;
        return HttpResponse.json(tokens());
      }),
      http.post(`${API_URL}/api/auth/login`, () =>
        HttpResponse.json({ status: 401, title: 'x', code: 'unauthorized' }, { status: 401 }),
      ),
    );
    await expect(apiFetch('/api/auth/login', { method: 'POST' })).rejects.toMatchObject({
      status: 401,
    });
    expect(refreshCalls).toBe(0);
  });

  const unauthorized = () =>
    HttpResponse.json({ status: 401, title: 'x', code: 'unauthorized' }, { status: 401 });

  it.each([
    ['5xx', () => HttpResponse.json({ status: 503, title: 'x' }, { status: 503 }), 503],
    [
      '429',
      () =>
        HttpResponse.json({ status: 429, title: 'x', code: 'too_many_requests' }, { status: 429 }),
      429,
    ],
    ['ağ hatası', () => HttpResponse.error(), 0],
  ])('refresh %s ile başarısızsa oturum ve token korunur', async (_ad, refreshResponse, status) => {
    accessTokenStore.set('eski');
    const expired = vi.fn();
    setSessionExpiredHandler(expired);
    server.use(
      http.post(`${API_URL}/api/auth/refresh`, refreshResponse),
      http.get(`${API_URL}/api/ornek`, unauthorized),
    );
    await expect(apiFetch('/api/ornek')).rejects.toMatchObject({ status });
    expect(expired).not.toHaveBeenCalled();
    expect(accessTokenStore.get()).toBe('eski');
  });

  it('refresh 403 verirse oturum biter', async () => {
    accessTokenStore.set('eski');
    const expired = vi.fn();
    setSessionExpiredHandler(expired);
    server.use(
      http.post(`${API_URL}/api/auth/refresh`, () =>
        HttpResponse.json({ status: 403, title: 'x', code: 'forbidden' }, { status: 403 }),
      ),
      http.get(`${API_URL}/api/ornek`, unauthorized),
    );
    await expect(apiFetch('/api/ornek')).rejects.toMatchObject({ status: 401 });
    expect(expired).toHaveBeenCalledTimes(1);
  });

  it('yenilemeden sonra yine 401 gelirse oturum biter', async () => {
    accessTokenStore.set('eski');
    const expired = vi.fn();
    setSessionExpiredHandler(expired);
    server.use(
      http.post(`${API_URL}/api/auth/refresh`, () => HttpResponse.json(tokens('yeni'))),
      http.get(`${API_URL}/api/ornek`, unauthorized),
    );
    await expect(apiFetch('/api/ornek')).rejects.toMatchObject({ status: 401 });
    expect(expired).toHaveBeenCalledTimes(1);
    expect(accessTokenStore.get()).toBeNull();
  });

  it("401 alan isteğin token'ı eskimişse (başkası yenilemiş) yeni refresh başlatmaz", async () => {
    accessTokenStore.set('eski');
    let refreshCalls = 0;
    server.use(
      http.post(`${API_URL}/api/auth/refresh`, () => {
        refreshCalls++;
        return HttpResponse.json(tokens('yeni2'));
      }),
      http.get(`${API_URL}/api/ornek`, async ({ request }) => {
        if (request.headers.get('Authorization') === 'Bearer eski') {
          // İstek uçtayken başka bir akış token'ı yeniledi.
          accessTokenStore.set('yeni');
          return unauthorized();
        }
        return HttpResponse.json({ ok: true });
      }),
    );
    await apiFetch('/api/ornek');
    expect(refreshCalls).toBe(0);
  });
});
