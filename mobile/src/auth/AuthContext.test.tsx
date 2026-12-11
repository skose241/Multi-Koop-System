import { act, waitFor } from '@testing-library/react-native';
import { apiFetch, refreshSession } from '../api/client';
import { ApiError } from '../api/errors';
import type { AuthTokensDto } from '../api/generated/model';
import { accessTokenStore } from '../api/session';
import { STORAGE_TIMEOUT_MS } from '../api/tokenStorage';
import { getOfflineStore } from '../offline/store';
import { makePackage } from '../test/offlineHarness';
import { auth, deferred, setupAuth } from '../test/authHarness';
import { json, mockFetch, problem, tokens } from '../test/fetchMock';
import { secureStoreData, secureStoreFailures, secureStoreGate } from '../test/secureStoreMock';

const REFRESH_KEY = 'mk_refresh_token';
const DEVICE_KEY = 'mk_device_token';
const T = (n: string) => tokens(n) as AuthTokensDto;
const meOf = (name: string) =>
  json(200, { userId: name, fullName: name, householdId: null, permissions: [] });

describe('AuthProvider: önbellek ayrımı', () => {
  it('farklı kullanıcı girince öncekinin önbelleği silinir; çıkışta da silinir', async () => {
    mockFetch({
      'POST /api/auth/refresh': () => problem(401, 'unauthorized'),
      'GET /api/me': () => meOf('İkinci Kişi'),
      'POST /api/auth/logout': () => new Response(null, { status: 204 }),
    });
    const queryClient = await setupAuth();
    queryClient.setQueryData(['birinci-kullanici-verisi'], { gizli: true });

    await act(async () => auth().signIn(T('1')));
    expect(queryClient.getQueryData(['birinci-kullanici-verisi'])).toBeUndefined();
    expect(auth().me?.fullName).toBe('İkinci Kişi');

    queryClient.setQueryData(['ikinci-kullanici-verisi'], 1);
    await act(async () => {
      await auth().signOut();
    });
    expect(queryClient.getQueryData(['ikinci-kullanici-verisi'])).toBeUndefined();
    expect(auth().status).toBe('anonymous');
    expect(auth().me).toBeNull();
  });
});

describe('AuthProvider: yerel veri ayrımı', () => {
  it('girişte önceki kullanıcının paketi/profili, yeni belirteç yazılıp /me istenmeden ÖNCE silinir', async () => {
    const repo = await getOfflineStore();
    await repo.saveProfile('u-old', 'Eski Kişi', '2026-12-10T08:00:00Z');
    await repo.savePackage('u-old', makePackage());
    const original = repo.clearSessionData.bind(repo);
    let cleared = false;
    jest.spyOn(repo, 'clearSessionData').mockImplementation(async () => {
      await new Promise((r) => setTimeout(r, 150)); // yavaş silme
      await original();
      cleared = true;
    });
    let clearedAtMe: boolean | null = null;
    mockFetch({
      'POST /api/auth/refresh': () => problem(401, 'unauthorized'),
      'GET /api/me': () => {
        clearedAtMe = cleared;
        return meOf('Yeni Kişi');
      },
    });
    await setupAuth();
    await act(async () => auth().signIn(T('1')));
    expect(clearedAtMe).toBe(true);
    expect(await repo.getPackage('u-old')).toBeNull();
    expect(await repo.getProfile()).toBeNull();
  });
});

describe('Yanıt vermeyen güvenli depo', () => {
  it('açılış takılmaz, zorla çıkış çalışır; depo açılınca belirteçler silinir', async () => {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    secureStoreData.set(DEVICE_KEY, 'device-1');
    const readGate = deferred<void>();
    secureStoreGate.reads = readGate.promise;
    const api = mockFetch({});
    jest.useFakeTimers();
    try {
      await setupAuth();
      expect(auth().status).toBe('loading');
      await act(async () => {
        await jest.advanceTimersByTimeAsync(STORAGE_TIMEOUT_MS);
      });
      expect(auth().status).toBe('unavailable');
      expect(auth().unavailableReason).toBe('storage');
      expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-0'); // hiçbir şey silinmedi

      let out: Promise<boolean> | undefined;
      await act(async () => {
        out = auth().signOut({ force: true });
        await Promise.resolve();
      });
      expect(auth().status).toBe('anonymous'); // depo hâlâ asılı
      await act(async () => {
        await jest.advanceTimersByTimeAsync(STORAGE_TIMEOUT_MS);
      });
      await expect(out).resolves.toBe(true);

      secureStoreGate.reads = null;
      readGate.resolve();
      await act(async () => {
        await jest.advanceTimersByTimeAsync(0);
      });
      expect(secureStoreData.size).toBe(0);
      expect(api.count('POST /api/auth/refresh')).toBe(0);
    } finally {
      secureStoreGate.reads = null;
      readGate.resolve();
      jest.useRealTimers();
    }
  });
});

describe('Oturum geçiş yarışları', () => {
  /** Açılışta oturum açık (refresh-1); sonraki refresh çağrıları `gate` ile elle bırakılır. */
  async function authenticated(extra: Record<string, () => Response | Promise<Response>> = {}) {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    secureStoreData.set(DEVICE_KEY, 'device-1');
    const gate = deferred<Response>();
    let refreshCalls = 0;
    const api = mockFetch({
      'POST /api/auth/refresh': () =>
        ++refreshCalls === 1 ? json(200, tokens('1')) : gate.promise,
      'GET /api/me': () => meOf('A'),
      'POST /api/auth/logout': () => new Response(null, { status: 204 }),
      ...extra,
    });
    await setupAuth();
    await waitFor(() => expect(auth().status).toBe('authenticated'));
    return { api, gate };
  }

  it('zorla çıkıştan sonra gelen eski refresh yanıtı belirteçleri geri yazmaz', async () => {
    const { api, gate } = await authenticated();
    const pending = refreshSession();
    await waitFor(() => expect(api.count('POST /api/auth/refresh')).toBe(2));

    await act(async () => {
      await auth().signOut({ force: true });
    });
    gate.resolve(json(200, tokens('2')));

    await expect(pending).resolves.toEqual({ kind: 'stale' });
    expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
    expect(secureStoreData.has(DEVICE_KEY)).toBe(false);
    expect(accessTokenStore.get()).toBeNull();
    expect(auth().status).toBe('anonymous');
  });

  it("normal çıkış uçuştaki refresh'i bekler ve logout'u en güncel belirteçle gönderir", async () => {
    const { api, gate } = await authenticated();
    const pending = refreshSession();
    await waitFor(() => expect(api.count('POST /api/auth/refresh')).toBe(2));

    let done = false;
    const out = act(async () => {
      await auth().signOut();
      done = true;
    });
    await act(async () => {
      await new Promise((r) => setTimeout(r, 20));
    });
    expect(api.count('POST /api/auth/logout')).toBe(0);
    expect(done).toBe(false);

    gate.resolve(json(200, tokens('2')));
    await out;
    await pending;
    expect(api.of('POST /api/auth/logout')[0]!.body).toEqual({ refreshToken: 'refresh-2' });
    expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
    expect(auth().status).toBe('anonymous');
  });

  it('yavaş depo yazması bitmeden çıkış istenirse temizlik son sözü söyler', async () => {
    const { api, gate } = await authenticated();
    const writeGate = deferred<void>();
    const pending = refreshSession();
    await waitFor(() => expect(api.count('POST /api/auth/refresh')).toBe(2));
    secureStoreGate.writes = writeGate.promise;
    gate.resolve(json(200, tokens('2')));
    await waitFor(() => expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1'));

    const out = act(async () => {
      await auth().signOut({ force: true });
    });
    writeGate.resolve();
    await out;
    await pending;

    expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
    expect(accessTokenStore.get()).toBeNull();
  });

  it.each([200, 401])(
    'çıkış + başka kullanıcı girişi: eski isteğin %i yanıtı yeni oturumu bozmaz',
    async (status) => {
      const old = deferred<Response>();
      const { api } = await authenticated({
        'GET /api/data': () => old.promise,
        // Yeni kullanıcı B
      });
      const stale = apiFetch('/api/data').catch((e: unknown) => e);
      await waitFor(() => expect(api.count('GET /api/data')).toBe(1));

      await act(async () => {
        await auth().signOut({ force: true });
      });
      await act(async () => auth().signIn(T('B')));
      expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-B');

      old.resolve(status === 200 ? json(200, {}) : problem(401, 'unauthorized'));
      const result = await stale;
      if (status === 401) expect(result).toBeInstanceOf(ApiError);

      expect(api.count('POST /api/auth/refresh')).toBe(1); // yalnızca açılıştaki
      expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-B');
      expect(accessTokenStore.get()).toBe('access-B');
      expect(auth().status).toBe('authenticated');
    },
  );

  it("eski oturumun refresh'i yeni girişten sonra 401 verse de yeni oturum silinmez", async () => {
    const { api, gate } = await authenticated({
      'GET /api/data': () => problem(401, 'unauthorized'),
    });
    const stale = apiFetch('/api/data').catch((e: unknown) => e);
    await waitFor(() => expect(api.count('POST /api/auth/refresh')).toBe(2));

    await act(async () => {
      await auth().signOut({ force: true });
    });
    await act(async () => auth().signIn(T('B')));
    gate.resolve(problem(401, 'unauthorized'));
    await stale;

    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-B');
    expect(accessTokenStore.get()).toBe('access-B');
    expect(auth().status).toBe('authenticated');
  });

  it('önceki oturumun getMe yanıtı sonradan gelse de yeni kullanıcı görünür', async () => {
    const slowMe = deferred<Response>();
    let calls = 0;
    mockFetch({
      'POST /api/auth/refresh': () => problem(401, 'unauthorized'),
      'GET /api/me': () => (++calls === 1 ? slowMe.promise : meOf('B')),
    });
    await setupAuth();
    await waitFor(() => expect(auth().status).toBe('anonymous'));

    const first = auth().signIn(T('A'));
    await waitFor(() => expect(calls).toBe(1));
    await act(async () => auth().signIn(T('B')));
    expect(auth().me?.fullName).toBe('B');

    await act(async () => {
      slowMe.resolve(meOf('A'));
      await first;
    });
    expect(auth().me?.fullName).toBe('B');
  });

  it('çıkışta depo okunamazsa "başarılı çıkış" sayılmaz; oturum ve belirteçler korunur', async () => {
    const { api } = await authenticated();
    secureStoreFailures.getItem = Infinity;
    let ok: boolean | undefined;
    await act(async () => {
      ok = await auth().signOut();
    });
    expect(ok).toBe(false);
    expect(api.count('POST /api/auth/logout')).toBe(0);
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1');
    expect(auth().status).toBe('authenticated');

    // Kullanıcı zorla çıkabilir.
    await act(async () => {
      ok = await auth().signOut({ force: true });
    });
    expect(ok).toBe(true);
    expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
  });
});
