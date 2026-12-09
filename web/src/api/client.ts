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
  if (!headers.has('Accept')) headers.set('Accept', 'application/json');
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

/**
 * İsteği access token ile gönderir; 401'de bir kez oturumu yeniler ve tekrar dener. Yanıtı (hatalı olsa da) döndürür;
 * oturum bittiyse `endSession` çağrılır, geçici refresh hatasında ApiError fırlatır.
 */
async function fetchWithRefresh(url: string, options: RequestInit): Promise<Response> {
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
  return response;
}

/** Orval mutator'ı: başarılı yanıtı {data,status,headers} olarak döner, hatada ApiError fırlatır. */
export async function apiFetch<T>(url: string, options: RequestInit = {}): Promise<T> {
  const response = await fetchWithRefresh(url, options);
  const body = await parseBody(response);
  if (!response.ok) throw ApiError.fromProblem(response.status, body);
  return { data: body, status: response.status, headers: response.headers } as T;
}

export interface DownloadedFile {
  blob: Blob;
  /** Content-Disposition'dan alınan dosya adı (yoksa null). */
  filename: string | null;
}

/** Dosya adından yol ayraçlarını ve kontrol karakterlerini atar; boş kalırsa null. */
function sanitizeFilename(name: string): string | null {
  // eslint-disable-next-line no-control-regex
  const cleaned = name.replace(/[\u0000-\u001f\u007f]/g, '');
  const base = cleaned.split(/[\\/]/).pop()?.trim() ?? '';
  return base === '' || base === '.' || base === '..' ? null : base;
}

/**
 * İkili dosya indirir (ör. .xlsx). Orval `apiFetch` yanıtı JSON gibi okuduğu için dosya uçlarında kullanılmaz;
 * bu işlev aynı oturum/refresh mantığıyla ham `fetch` yapar ve yanıtı `Blob` olarak döner.
 */
export async function apiDownload(
  url: string,
  options: RequestInit = {},
  /** Beklenen uzantı (ör. `.xlsx`); sunucunun verdiği ad bununla bitmiyorsa filename null döner (çağıran varsayılan ada düşer). */
  expectedExtension?: string,
): Promise<DownloadedFile> {
  const headers = new Headers(options.headers);
  if (!headers.has('Accept')) headers.set('Accept', '*/*');
  const response = await fetchWithRefresh(url, { ...options, headers });
  if (!response.ok) throw ApiError.fromProblem(response.status, await parseBody(response));
  return {
    blob: await response.blob(),
    filename: parseContentDispositionFilename(
      response.headers.get('Content-Disposition'),
      expectedExtension,
    ),
  };
}

/** `filename*=UTF-8''...` (öncelikli) ya da `filename="..."` değerini çözer. */
export function parseContentDispositionFilename(
  header: string | null,
  expectedExtension?: string,
): string | null {
  const name = rawFilename(header);
  const safe = name === null ? null : sanitizeFilename(name);
  if (safe === null) return null;
  if (expectedExtension && !safe.toLowerCase().endsWith(expectedExtension.toLowerCase())) {
    return null;
  }
  return safe;
}

function rawFilename(header: string | null): string | null {
  if (!header) return null;
  const star = /filename\*\s*=\s*[^']*'[^']*'([^;]+)/i.exec(header);
  if (star?.[1]) {
    try {
      return decodeURIComponent(star[1].trim());
    } catch {
      // geçersiz kodlama: düz filename'e düşülür
    }
  }
  const plain = /filename\s*=\s*(?:"([^"]*)"|([^;]+))/i.exec(header);
  const name = (plain?.[1] ?? plain?.[2])?.trim();
  return name ? name : null;
}

/** Orval'ın üretilen hook'larda hata tipi olarak kullandığı tip (mutator hatada daima ApiError fırlatır). */
// Orval ErrorType<E> imzasını bekler; E (ApiProblem) ne olursa olsun çalışma zamanındaki hata ApiError'dır.
export type ErrorType<E> = E extends unknown ? ApiError : never;

export default apiFetch;
