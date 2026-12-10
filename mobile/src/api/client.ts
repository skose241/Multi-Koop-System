import { getApiBaseUrl } from './config';
import { ApiError, NETWORK_ERROR_CODE, STORAGE_ERROR_CODE } from './errors';
import { accessTokenStore, notifySessionExpired, sessionEpoch } from './session';
import { rawStorage, tokenStorage } from './tokenStorage';

const AUTH_PREFIX = '/api/auth/';
const REFRESH_URL = '/api/auth/refresh';
const REQUEST_TIMEOUT_MS = 20_000;
/** Refresh için kısa zaman aşımı ve en çok 1 otomatik tekrar: toplam 16 sn < sunucunun 30 sn tolerans süresi. */
const REFRESH_TIMEOUT_MS = 8_000;
const REFRESH_NETWORK_RETRIES = 1;

/** Bu uçlara access token eklenmez. */
const NO_BEARER = ['login', 'otp', 'refresh', 'logout'].map((p) => AUTH_PREFIX + p);

export interface ApiResponse<T> {
  data: T;
  status: number;
  headers: Headers;
}

async function parseBody(response: Response): Promise<unknown> {
  const text = response.status === 204 ? '' : await response.text();
  if (!text) return undefined;
  try {
    return JSON.parse(text);
  } catch {
    return undefined;
  }
}

function isAbort(cause: unknown): boolean {
  return (
    typeof cause === 'object' &&
    cause !== null &&
    (cause as { name?: string }).name === 'AbortError'
  );
}

/**
 * Ham istek. Mobil, belirteç modunu kullanır: `X-Auth-Mode: cookie` başlığı GÖNDERİLMEZ;
 * refresh/cihaz belirteçleri yanıt gövdesinde gelir. Zaman aşımı ve ağ hataları ApiError(status 0) olur.
 */
async function rawFetch(
  url: string,
  options: RequestInit,
  timeoutMs: number = REQUEST_TIMEOUT_MS,
): Promise<Response> {
  const headers = new Headers(options.headers);
  if (!headers.has('Accept')) headers.set('Accept', 'application/json');
  const token = accessTokenStore.get();
  if (token && !NO_BEARER.some((p) => url.startsWith(p))) {
    headers.set('Authorization', `Bearer ${token}`);
  }
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  const outer = options.signal;
  const onOuterAbort = () => controller.abort();
  outer?.addEventListener('abort', onOuterAbort);
  try {
    return await fetch(`${getApiBaseUrl()}${url}`, {
      ...options,
      headers,
      signal: controller.signal,
    });
  } catch (cause) {
    if (outer?.aborted && isAbort(cause)) throw cause;
    throw new ApiError({ status: 0, title: 'Sunucuya ulaşılamadı', code: NETWORK_ERROR_CODE });
  } finally {
    clearTimeout(timer);
    outer?.removeEventListener('abort', onOuterAbort);
  }
}

interface TokenBody {
  accessToken?: string;
  refreshToken?: string | null;
  deviceToken?: string | null;
}

const storageError = () =>
  new ApiError({ status: 500, title: 'Güvenli depo hatası', code: STORAGE_ERROR_CODE });

/**
 * Sunucudan gelen belirteçleri saklar. SIRA ÖNEMLİDİR: yeni refresh belirteci kalıcı yazılmadan access token
 * belleğe alınmaz ve eski refresh belirteci silinmez (yazma eskisinin üstüne yazar). Yazma başarısız olursa
 * bir kez daha denenir; yine olmazsa hata fırlatır. Cihaz belirteci yalnızca sunucu yenisini verdiyse değişir.
 *
 * `expectedEpoch` verilirse, oturum değiştiyse hiçbir şey yazılmaz ve `false` döner. Kontrol, depo sırasının
 * İÇİNDE yazmadan hemen önce yapılır; yazma sürerken oturum değişirse access token alınmaz (arkasından gelen
 * temizlik zaten sıradadır ve son sözü söyler).
 */
export async function persistTokens(tokens: TokenBody, expectedEpoch?: number): Promise<boolean> {
  if (!tokens.accessToken || !tokens.refreshToken) throw new ApiError({ status: 502 });
  const { accessToken, refreshToken, deviceToken } = tokens;
  const stale = () => expectedEpoch !== undefined && sessionEpoch.get() !== expectedEpoch;
  return tokenStorage.exclusive(async () => {
    if (stale()) return false;
    try {
      try {
        await rawStorage.setRefresh(refreshToken);
      } catch {
        await rawStorage.setRefresh(refreshToken);
      }
      if (deviceToken) await rawStorage.setDevice(deviceToken);
    } catch {
      throw storageError();
    }
    if (stale()) return false;
    accessTokenStore.set(accessToken);
    return true;
  });
}

export type RefreshResult =
  | { kind: 'ok' }
  /** Refresh 401/403 verdi ya da saklı refresh belirteci yok: oturum gerçekten bitti. */
  | { kind: 'invalid' }
  /** Ağ hatası, 5xx, 429, depo hatası vb.: oturum bitmiş sayılmaz, belirteçler korunur. */
  | { kind: 'error'; error: ApiError }
  /** Refresh sürerken oturum değişti (çıkış/giriş): sonuç uygulanmadı, çağıran bir şey yapmamalı. */
  | { kind: 'stale' };

let refreshInFlight: { epoch: number; promise: Promise<RefreshResult> } | null = null;

async function runRefresh(epoch: number): Promise<RefreshResult> {
  const stale = (): RefreshResult | null =>
    sessionEpoch.get() !== epoch ? { kind: 'stale' } : null;
  try {
    let stored: string | null;
    try {
      stored = await tokenStorage.getRefreshReliable();
    } catch {
      // Okuma hatası oturumu bitirmez ve hiçbir şeyi silmez.
      return stale() ?? { kind: 'error', error: storageError() };
    }
    const afterRead = stale();
    if (afterRead) return afterRead;
    if (!stored) return { kind: 'invalid' };

    // Zayıf ağ: kısa zaman aşımı; ağ hatası/zaman aşımında AYNI belirteçle en çok 1 tekrar
    // (sunucu aynı belirteci 30 sn tolere eder; en kötü durum 2 x 8 sn).
    let response: Response | null = null;
    let networkError: ApiError | null = null;
    for (let attempt = 0; attempt < 1 + REFRESH_NETWORK_RETRIES; attempt++) {
      try {
        response = await rawFetch(
          REFRESH_URL,
          {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ refreshToken: stored }),
          },
          REFRESH_TIMEOUT_MS,
        );
        break;
      } catch (e) {
        networkError =
          e instanceof ApiError ? e : new ApiError({ status: 0, code: NETWORK_ERROR_CODE });
        if (sessionEpoch.get() !== epoch) break;
      }
    }
    const afterFetch = stale();
    if (afterFetch) return afterFetch;
    if (!response) {
      return {
        kind: 'error',
        error: networkError ?? new ApiError({ status: 0, code: NETWORK_ERROR_CODE }),
      };
    }

    if (response.status === 401 || response.status === 403) return { kind: 'invalid' };
    const body = await parseBody(response);
    if (!response.ok) return { kind: 'error', error: ApiError.fromProblem(response.status, body) };
    try {
      const written = await persistTokens((body ?? {}) as TokenBody, epoch);
      if (!written) return { kind: 'stale' };
    } catch (e) {
      return { kind: 'error', error: e instanceof ApiError ? e : storageError() };
    }
    return { kind: 'ok' };
  } catch (e) {
    return {
      kind: 'error',
      error: e instanceof ApiError ? e : new ApiError({ status: 0, code: NETWORK_ERROR_CODE }),
    };
  }
}

/**
 * Saklı refresh belirteciyle yeni belirteç çifti alır. Aynı oturumdaki eşzamanlı çağrılar TEK isteği paylaşır
 * (aynı belirteç tolerans süresinden sonra yeniden kullanılırsa sunucu bunu çalınma sayar).
 * Farklı oturumlar (epoch) arasında istek paylaşılmaz.
 */
export function refreshSession(epoch: number = sessionEpoch.get()): Promise<RefreshResult> {
  if (refreshInFlight && refreshInFlight.epoch === epoch) return refreshInFlight.promise;
  const entry: { epoch: number; promise: Promise<RefreshResult> } = {
    epoch,
    promise: Promise.resolve({ kind: 'stale' } as RefreshResult),
  };
  entry.promise = runRefresh(epoch).finally(() => {
    if (refreshInFlight === entry) refreshInFlight = null;
  });
  refreshInFlight = entry;
  return entry.promise;
}

/** Uçuştaki refresh varsa bitmesini bekler (sonucu önemsemez). */
export async function waitForRefresh(): Promise<void> {
  await refreshInFlight?.promise.catch(() => undefined);
}

/**
 * Sunucu oturumu reddetti: bellek ve refresh belirteci silinir; cihaz belirteci kalır (cihaz tanıması sürer).
 * Yalnızca isteğin başladığı oturum hâlâ geçerliyse uygulanır; aksi halde (çıkış/yeni giriş olmuş) hiçbir şey yapmaz.
 * Silme, depo sırasında olduğundan sonradan gelen yeni girişin yazmasını silemez.
 */
export function endSession(epoch: number, notify = true): boolean {
  if (sessionEpoch.get() !== epoch) return false;
  sessionEpoch.bump();
  accessTokenStore.set(null);
  void tokenStorage.clearRefresh().catch(() => undefined);
  if (notify) notifySessionExpired();
  return true;
}

/**
 * İsteği access token ile gönderir; 401'de bir kez oturumu yeniler ve tekrar dener. Oturum yalnızca sunucu
 * 401/403 verirse biter; geçici refresh hatasında ApiError fırlatılır ve belirteçler korunur.
 * İstek sürerken oturum değiştiyse (çıkış/yeni giriş) yenileme, tekrar deneme ve oturum sonlandırma yapılmaz.
 */
async function fetchWithRefresh(url: string, options: RequestInit): Promise<Response> {
  const epoch = sessionEpoch.get();
  const usedToken = accessTokenStore.get();
  let response = await rawFetch(url, options);

  // Giriş/OTP/refresh/çıkış uçları kendi 401'ini yönetir; PIN değiştirme oturumlu uçtur.
  const isAuthUrl = url.startsWith(AUTH_PREFIX) && !url.startsWith(AUTH_PREFIX + 'change-pin');
  if (response.status === 401 && !isAuthUrl && sessionEpoch.get() === epoch) {
    const current = accessTokenStore.get();
    if (current && current !== usedToken) {
      // Başka bir istek token'ı zaten yeniledi: yeni refresh başlatmadan tekrar dene.
      response = await rawFetch(url, options);
      if (response.status === 401) endSession(epoch);
    } else {
      const result = await refreshSession(epoch);
      if (result.kind === 'stale' || sessionEpoch.get() !== epoch) return response;
      if (result.kind === 'ok') {
        response = await rawFetch(url, options);
        if (response.status === 401) endSession(epoch);
      } else if (result.kind === 'invalid') {
        endSession(epoch);
      } else {
        throw result.error;
      }
    }
  }
  return response;
}

/** Orval mutator'ı: başarılı yanıtı {data,status,headers} olarak döner, hatada ApiError fırlatır. */
export async function apiFetch<T>(url: string, options: RequestInit = {}): Promise<T> {
  const response = await fetchWithRefresh(url, options);
  const body = await parseBody(response);
  if (!response.ok) throw ApiError.fromProblem(response.status, body);
  return { data: body, status: response.status, headers: response.headers } as T;
}

/** Orval'ın üretilen hook'larda hata tipi olarak kullandığı tip (mutator hatada daima ApiError fırlatır). */
// Orval ErrorType<E> imzasını bekler; E ne olursa olsun çalışma zamanındaki hata ApiError'dır.
export type ErrorType<E> = E extends unknown ? ApiError : never;

export default apiFetch;
