import { secureStoreData, secureStoreFailures } from '../test/secureStoreMock';
import { json, mockFetch, problem, tokens } from '../test/fetchMock';
import { apiFetch, beginCredentialChange, persistTokens, refreshSession } from './client';
import { ApiError, STORAGE_ERROR_CODE } from './errors';
import { accessTokenStore, setSessionExpiredHandler } from './session';

const REFRESH_KEY = 'mk_refresh_token';
const DEVICE_KEY = 'mk_device_token';

beforeEach(() => {
  accessTokenStore.set('access-old');
  secureStoreData.set(REFRESH_KEY, 'refresh-1');
  secureStoreData.set(DEVICE_KEY, 'device-1');
});

/** /api/me yalnızca güncel access token ile 200 döner. */
const me = (req: { headers: Headers }) =>
  req.headers.get('Authorization') === 'Bearer access-2'
    ? json(200, { userId: 'u1' })
    : problem(401, 'unauthorized');

describe('API istemcisi: oturum yenileme', () => {
  it("eşzamanlı 401'ler tek refresh isteğini paylaşır; dönen belirteç saklanır", async () => {
    const expired = jest.fn();
    setSessionExpiredHandler(expired);
    let storedWhenRetried: string | undefined;
    const api = mockFetch({
      'GET /api/me': (req) => {
        if (req.headers.get('Authorization') === 'Bearer access-2') {
          storedWhenRetried = secureStoreData.get(REFRESH_KEY);
        }
        return me(req);
      },
      'POST /api/auth/refresh': async () => {
        await new Promise((r) => setTimeout(r, 20));
        return json(200, tokens('2'));
      },
    });

    const [a, b, c] = await Promise.all([
      apiFetch('/api/me'),
      apiFetch('/api/me'),
      apiFetch('/api/me'),
    ]);

    expect(api.count('POST /api/auth/refresh')).toBe(1);
    expect(api.of('POST /api/auth/refresh')[0]?.body).toEqual({ refreshToken: 'refresh-1' });
    expect([a, b, c].every((r) => (r as { status: number }).status === 200)).toBe(true);
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-2');
    // Yeni refresh belirteci, istek yeni access token ile tekrarlanmadan ÖNCE kalıcı yazılmıştır.
    expect(storedWhenRetried).toBe('refresh-2');
    expect(accessTokenStore.get()).toBe('access-2');
    expect(secureStoreData.get(DEVICE_KEY)).toBe('device-1');
    expect(expired).not.toHaveBeenCalled();
  });

  it.each([401, 403])(
    'refresh %i verirse oturum biter ve refresh belirteci silinir',
    async (status) => {
      const expired = jest.fn();
      setSessionExpiredHandler(expired);
      mockFetch({
        'GET /api/me': () => problem(401, 'unauthorized'),
        'POST /api/auth/refresh': () => problem(status, 'unauthorized'),
      });

      await expect(apiFetch('/api/me')).rejects.toMatchObject({ status: 401 });
      expect(expired).toHaveBeenCalledTimes(1);
      expect(accessTokenStore.get()).toBeNull();
      expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
    },
  );

  it('ağ hatasında oturum ve belirteçler korunur, ApiError(0) fırlatılır', async () => {
    const expired = jest.fn();
    setSessionExpiredHandler(expired);
    mockFetch({
      'GET /api/me': () => problem(401, 'unauthorized'),
      'POST /api/auth/refresh': () => new Error('network'),
    });

    const error = await apiFetch('/api/me').catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).isNetworkError).toBe(true);
    expect(expired).not.toHaveBeenCalled();
    expect(accessTokenStore.get()).toBe('access-old');
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1');
  });

  it.each([500, 503, 429])('refresh %i verirse oturum ve belirteçler korunur', async (status) => {
    const expired = jest.fn();
    setSessionExpiredHandler(expired);
    mockFetch({
      'GET /api/me': () => problem(401, 'unauthorized'),
      'POST /api/auth/refresh': () => problem(status, 'server_error'),
    });

    const error = await apiFetch('/api/me').catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(status);
    expect(expired).not.toHaveBeenCalled();
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1');
    expect(accessTokenStore.get()).toBe('access-old');
  });

  it('yeni belirteç yazılamazsa eski refresh belirteci silinmez ve oturum korunur', async () => {
    const expired = jest.fn();
    setSessionExpiredHandler(expired);
    secureStoreFailures.setItem = 2;
    mockFetch({
      'GET /api/me': () => problem(401, 'unauthorized'),
      'POST /api/auth/refresh': () => json(200, tokens('2')),
    });

    const result = await refreshSession();
    expect(result.kind).toBe('error');
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1');
    expect(accessTokenStore.get()).toBe('access-old');
    expect(expired).not.toHaveBeenCalled();
  });

  it('saklı refresh belirteci yoksa sunucuya gitmeden "invalid" döner', async () => {
    secureStoreData.delete(REFRESH_KEY);
    const api = mockFetch({});
    await expect(refreshSession()).resolves.toEqual({ kind: 'invalid' });
    expect(api.requests).toHaveLength(0);
  });

  it('sunucu yeni cihaz belirteci verirse saklanır, vermezse eskisi kalır', async () => {
    await persistTokens(tokens('2', { deviceToken: 'device-2' }));
    expect(secureStoreData.get(DEVICE_KEY)).toBe('device-2');
    await persistTokens(tokens('3'));
    expect(secureStoreData.get(DEVICE_KEY)).toBe('device-2');
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-3');
  });

  it('mobil istemci X-Auth-Mode (çerez modu) başlığı göndermez; giriş uçlarına Bearer eklemez', async () => {
    const api = mockFetch({ 'POST /api/auth/login': () => json(200, tokens('1')) });
    await apiFetch('/api/auth/login', { method: 'POST', body: '{}' });
    const req = api.requests[0]!;
    expect(req.headers.has('X-Auth-Mode')).toBe(false);
    expect(req.headers.has('Authorization')).toBe(false);
  });

  it('giriş ucundaki 401 oturum yenilemeyi tetiklemez', async () => {
    const api = mockFetch({ 'POST /api/auth/login': () => problem(401, 'unauthorized') });
    await expect(
      apiFetch('/api/auth/login', { method: 'POST', body: '{}' }),
    ).rejects.toBeInstanceOf(ApiError);
    expect(api.count('POST /api/auth/refresh')).toBe(0);
  });
});

describe('API istemcisi: depo okuma hatası', () => {
  it('okuma bir kez başarısız olursa bir kez daha denenir ve yenileme sürer', async () => {
    secureStoreFailures.getItem = 1;
    mockFetch({ 'POST /api/auth/refresh': () => json(200, tokens('2')) });
    await expect(refreshSession()).resolves.toEqual({ kind: 'ok' });
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-2');
  });

  it('okuma hep başarısız olursa "error" döner; oturum bitmez, hiçbir şey silinmez, istek atılmaz', async () => {
    const expired = jest.fn();
    setSessionExpiredHandler(expired);
    secureStoreFailures.getItem = Infinity;
    const api = mockFetch({});
    const result = await refreshSession();
    expect(result.kind).toBe('error');
    expect((result as { error: ApiError }).error.code).toBe(STORAGE_ERROR_CODE);
    expect(api.requests).toHaveLength(0);
    expect(expired).not.toHaveBeenCalled();
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1');
    expect(accessTokenStore.get()).toBe('access-old');
  });
});

describe('API istemcisi: zayıf ağda refresh', () => {
  beforeEach(() =>
    jest.useFakeTimers({ doNotFake: ['nextTick', 'queueMicrotask', 'setImmediate'] }),
  );
  afterEach(() => jest.useRealTimers());

  it('yanıt gelmezse 8 sn sonra iptal eder, AYNI belirteçle bir kez tekrar dener, sonra pes eder', async () => {
    const api = mockFetch({
      'POST /api/auth/refresh': () => new Promise<Response>(() => undefined),
    });
    const pending = refreshSession();
    await jest.advanceTimersByTimeAsync(7_900);
    expect(api.count('POST /api/auth/refresh')).toBe(1);
    await jest.advanceTimersByTimeAsync(200);
    expect(api.count('POST /api/auth/refresh')).toBe(2);
    await jest.advanceTimersByTimeAsync(8_000);

    const result = await pending;
    expect(result.kind).toBe('error');
    expect((result as { error: ApiError }).error.isNetworkError).toBe(true);
    expect(api.count('POST /api/auth/refresh')).toBe(2);
    const [first, second] = api.of('POST /api/auth/refresh');
    expect(first!.body).toEqual({ refreshToken: 'refresh-1' });
    expect(second!.body).toEqual({ refreshToken: 'refresh-1' });
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1');
  });

  it('ilk deneme ağ hatası verir, tekrar başarılı olursa belirteç saklanır', async () => {
    let n = 0;
    const api = mockFetch({
      'POST /api/auth/refresh': () => (++n === 1 ? new Error('network') : json(200, tokens('2'))),
    });
    await expect(refreshSession()).resolves.toEqual({ kind: 'ok' });
    expect(api.count('POST /api/auth/refresh')).toBe(2);
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-2');
  });

  it.each([500, 429, 401])('sunucu %i yanıtı verirse otomatik tekrar yok', async (status) => {
    const api = mockFetch({ 'POST /api/auth/refresh': () => problem(status, 'x') });
    await refreshSession();
    expect(api.count('POST /api/auth/refresh')).toBe(1);
  });
});

describe('API istemcisi: PIN değişimi sırasında oturum', () => {
  const gate = () => {
    let open!: () => void;
    const promise = new Promise<void>((r) => (open = r));
    return { promise, open };
  };

  it('değişim sürerken yeni istekler bekletilir; bitince yeni belirteçle gider (401 yok, refresh yok)', async () => {
    const expired = jest.fn();
    setSessionExpiredHandler(expired);
    const api = mockFetch({
      'GET /api/me': me,
      'POST /api/auth/refresh': () => json(200, tokens('9')),
    });
    const end = beginCredentialChange();
    const pending = apiFetch('/api/me');
    await new Promise((r) => setTimeout(r, 30));
    expect(api.count('GET /api/me')).toBe(0); // bekliyor
    await persistTokens(tokens('2'));
    end();
    const res = (await pending) as { status: number };
    expect(res.status).toBe(200);
    expect(api.count('POST /api/auth/refresh')).toBe(0);
    expect(expired).not.toHaveBeenCalled();
  });

  it('değişim sırasında uçuştaki isteğe 401 gelirse oturum bitmez; yeni belirteçle bir kez tekrar denenir', async () => {
    const expired = jest.fn();
    setSessionExpiredHandler(expired);
    const held = gate();
    const api = mockFetch({
      'GET /api/me': async (req) => {
        if (req.headers.get('Authorization') === 'Bearer access-old') {
          await held.promise;
          return problem(401, 'unauthorized'); // sunucu eski belirteçleri iptal etti
        }
        return me(req);
      },
      'POST /api/auth/refresh': () => json(200, tokens('9')),
    });
    const inFlight = apiFetch('/api/me');
    await new Promise((r) => setTimeout(r, 10));
    const end = beginCredentialChange();
    await persistTokens(tokens('2'));
    end();
    held.open();
    const res = (await inFlight) as { status: number };
    expect(res.status).toBe(200);
    expect(api.count('GET /api/me')).toBe(2);
    expect(api.count('POST /api/auth/refresh')).toBe(0);
    expect(expired).not.toHaveBeenCalled();
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-2');
  });

  it('değişim başarısız olursa (belirteçler aynı) 401 normal yenileme yoluna düşer', async () => {
    const held = gate();
    const api = mockFetch({
      'GET /api/me': async (req) => {
        if (req.headers.get('Authorization') === 'Bearer access-old') {
          await held.promise;
          return problem(401, 'unauthorized');
        }
        return me(req);
      },
      'POST /api/auth/refresh': () => json(200, tokens('2')),
    });
    const inFlight = apiFetch('/api/me');
    await new Promise((r) => setTimeout(r, 10));
    const end = beginCredentialChange();
    end(); // PIN değişmedi
    held.open();
    const res = (await inFlight) as { status: number };
    expect(res.status).toBe(200);
    expect(api.count('POST /api/auth/refresh')).toBe(1);
  });

  it('yenileme sonrası son deneme PIN değişimine denk gelip 401 alırsa oturum bitmez', async () => {
    const expired = jest.fn();
    setSessionExpiredHandler(expired);
    const held = gate();
    const api = mockFetch({
      'GET /api/me': async (req) => {
        if (req.headers.get('Authorization') === 'Bearer access-2') await held.promise;
        return problem(401, 'unauthorized');
      },
      'POST /api/auth/refresh': () => json(200, tokens('2')),
    });
    const inFlight = apiFetch('/api/me').catch((e: unknown) => e);
    while (api.count('GET /api/me') < 2) await new Promise((r) => setTimeout(r, 5));
    const end = beginCredentialChange();
    held.open(); // 401, yeni belirteçler yazılmadan gelir
    await new Promise((r) => setTimeout(r, 10));
    await persistTokens(tokens('3'));
    end();
    await inFlight;
    expect(expired).not.toHaveBeenCalled();
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-3');
    expect(accessTokenStore.get()).toBe('access-3');
  });

  it('değişim bittikten sonra gerçek bir 401 oturumu yine bitirir', async () => {
    const expired = jest.fn();
    setSessionExpiredHandler(expired);
    mockFetch({
      'GET /api/me': () => problem(401, 'unauthorized'),
      'POST /api/auth/refresh': () => problem(401, 'unauthorized'),
    });
    const end = beginCredentialChange();
    end();
    await expect(apiFetch('/api/me')).rejects.toMatchObject({ status: 401 });
    expect(expired).toHaveBeenCalled();
  });
});

describe('API istemcisi: okuma zaman aşımı', () => {
  beforeEach(() => jest.useFakeTimers());
  afterEach(() => jest.useRealTimers());

  it('GET 12 sn içinde yanıt gelmezse iptal edilir ve ağ hatası (status 0) olur', async () => {
    const api = mockFetch({ 'GET /api/me': () => new Promise<Response>(() => undefined) });
    const pending = apiFetch('/api/me').catch((e: unknown) => e);
    await jest.advanceTimersByTimeAsync(11_900);
    expect(api.count('GET /api/me')).toBe(1);
    let settled = false;
    void pending.then(() => (settled = true));
    await jest.advanceTimersByTimeAsync(0);
    expect(settled).toBe(false);
    await jest.advanceTimersByTimeAsync(200);
    const error = (await pending) as ApiError;
    expect(error).toBeInstanceOf(ApiError);
    expect(error.isNetworkError).toBe(true);
    expect(api.count('GET /api/me')).toBe(1); // GET'te yeniden deneme yok (sorgu katmanı da denemez)
  });

  it("yazan istek (POST) 12 sn'de iptal edilmez; 20 sn'de edilir", async () => {
    const api = mockFetch({ 'POST /api/things': () => new Promise<Response>(() => undefined) });
    const pending = apiFetch('/api/things', { method: 'POST', body: '{}' }).catch(
      (e: unknown) => e,
    );
    let settled = false;
    void pending.then(() => (settled = true));
    await jest.advanceTimersByTimeAsync(13_000);
    expect(settled).toBe(false);
    await jest.advanceTimersByTimeAsync(7_100);
    expect(((await pending) as ApiError).isNetworkError).toBe(true);
    expect(api.count('POST /api/things')).toBe(1);
  });
});
