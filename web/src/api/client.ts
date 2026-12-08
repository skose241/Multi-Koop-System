import { ApiError, NETWORK_ERROR_CODE } from './errors';
import { accessTokenStore, notifySessionExpired } from './session';

const TEST_BASE_URL = 'http://localhost:5080';
const AUTH_PREFIX = '/api/auth/';
const REFRESH_URL = '/api/auth/refresh';

/**
 * API taban adresi. Panel ve API aynı alan adındadır; bu yüzden varsayılan boştur (göreli `/api/...`).
 * Geliştirmede Vite proxy `/api` isteklerini yerel API'ye iletir. Yalnızca test ortamında MSW için
 * mutlak adres kullanılır; `VITE_API_BASE_URL` verilmişse (boş dize dahil) o kullanılır.
 */
function resolveBaseUrl(): string {
  const configured = import.meta.env.VITE_API_BASE_URL as string | undefined;
  if (configured !== undefined && configured !== '') return configured.replace(/\/+$/, '');
  if (import.meta.env.MODE === 'test') return TEST_BASE_URL;
  return '';
}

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

async function rawFetch(url: string, options: RequestInit): Promise<Response> {
  const headers = new Headers(options.headers);
  headers.set('Accept', 'application/json');
  // Web paneli çerez modunu kullanır: refresh/cihaz belirteçleri httpOnly çerezlerde taşınır.
  if (url.startsWith(AUTH_PREFIX)) headers.set('X-Auth-Mode', 'cookie');
  const token = accessTokenStore.get();
  if (token && !url.startsWith(AUTH_PREFIX + 'login') && !url.startsWith(AUTH_PREFIX + 'otp')) {
    headers.set('Authorization', `Bearer ${token}`);
  }
  try {
    return await fetch(`${resolveBaseUrl()}${url}`, { ...options, headers });
  } catch (cause) {
    if (cause instanceof DOMException && cause.name === 'AbortError') throw cause;
    throw new ApiError({ status: 0, title: 'Sunucuya ulaşılamadı', code: NETWORK_ERROR_CODE });
  }
}

export type RefreshResult =
  | { kind: 'ok' }
  /** Refresh 401/403 verdi: oturum gerçekten bitti. */
  | { kind: 'invalid' }
  /** Ağ hatası, 5xx, 429 vb.: oturum bitmiş sayılmaz. */
  | { kind: 'error'; error: ApiError };

let refreshInFlight: Promise<RefreshResult> | null = null;

/**
 * Çerezdeki refresh belirteciyle yeni access token alır. Eşzamanlı çağrılar tek isteği paylaşır
 * (aynı refresh belirteci iki kez kullanılırsa sunucu bunu çalınma sayar).
 * Oturum yalnızca 401/403'te "invalid" sayılır; geçici hatalar "error" olarak döner.
 */
export function refreshSession(): Promise<RefreshResult> {
  refreshInFlight ??= (async (): Promise<RefreshResult> => {
    try {
      const response = await rawFetch(REFRESH_URL, { method: 'POST' });
      if (response.status === 401 || response.status === 403) return { kind: 'invalid' };
      const body = await parseBody(response);
      if (!response.ok)
        return { kind: 'error', error: ApiError.fromProblem(response.status, body) };
      const token = (body as { accessToken?: string } | undefined)?.accessToken;
      if (!token) return { kind: 'error', error: new ApiError({ status: 502 }) };
      accessTokenStore.set(token);
      return { kind: 'ok' };
    } catch (e) {
      return {
        kind: 'error',
        error: e instanceof ApiError ? e : new ApiError({ status: 0, code: NETWORK_ERROR_CODE }),
      };
    } finally {
      refreshInFlight = null;
    }
  })();
  return refreshInFlight;
}

function endSession(): void {
  accessTokenStore.set(null);
  notifySessionExpired();
}

/** Orval mutator'ı: başarılı yanıtı {data,status,headers} olarak döner, hatada ApiError fırlatır. */
export async function apiFetch<T>(url: string, options: RequestInit = {}): Promise<T> {
  const usedToken = accessTokenStore.get();
  let response = await rawFetch(url, options);

  // 401: bir kez yenile ve tekrar dene. Giriş/OTP/refresh uçları kendi 401'ini yönetir.
  const isAuthUrl = url.startsWith(AUTH_PREFIX) && !url.startsWith(AUTH_PREFIX + 'change-pin');
  if (response.status === 401 && !isAuthUrl) {
    const current = accessTokenStore.get();
    if (current && current !== usedToken) {
      // Başka bir istek token'ı zaten yeniledi: yeni refresh başlatmadan tekrar dene.
      response = await rawFetch(url, options);
      if (response.status === 401) endSession();
    } else {
      const result = await refreshSession();
      if (result.kind === 'ok') {
        response = await rawFetch(url, options);
        if (response.status === 401) endSession();
      } else if (result.kind === 'invalid') {
        endSession();
      } else {
        // Geçici hata: oturum ve önbellek korunur, hata olduğu gibi iletilir.
        throw result.error;
      }
    }
  }

  const body = await parseBody(response);
  if (!response.ok) throw ApiError.fromProblem(response.status, body);
  return { data: body, status: response.status, headers: response.headers } as T;
}

/** Orval'ın üretilen hook'larda hata tipi olarak kullandığı tip (mutator hatada daima ApiError fırlatır). */
// Orval ErrorType<E> imzasını bekler; E (ApiProblem) ne olursa olsun çalışma zamanındaki hata ApiError'dır.
export type ErrorType<E> = E extends unknown ? ApiError : never;

export default apiFetch;
