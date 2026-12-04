import { ApiError, NETWORK_ERROR_CODE } from './errors';

const DEFAULT_DEV_BASE_URL = 'http://localhost:5080';

function resolveBaseUrl(): string {
  const configured = import.meta.env.VITE_API_BASE_URL as string | undefined;
  if (configured) return configured.replace(/\/+$/, '');
  if (import.meta.env.DEV || import.meta.env.MODE === 'test') return DEFAULT_DEV_BASE_URL;
  throw new Error('VITE_API_BASE_URL tanımlı değil.');
}

/**
 * Her isteğe eklenecek başlıklar. İleride JWT (Authorization: Bearer ...) buradan eklenecek.
 * Şimdilik token yok.
 */
function buildAuthHeaders(): Record<string, string> {
  return {};
}

export interface ApiResponse<T> {
  data: T;
  status: number;
  headers: Headers;
}

/** Orval mutator'ı: başarılı yanıtı {data,status,headers} olarak döner, hatada ApiError fırlatır. */
export async function apiFetch<T>(url: string, options: RequestInit = {}): Promise<T> {
  const headers = new Headers(options.headers);
  headers.set('Accept', 'application/json');
  for (const [k, v] of Object.entries(buildAuthHeaders())) headers.set(k, v);

  let response: Response;
  try {
    response = await fetch(`${resolveBaseUrl()}${url}`, { ...options, headers });
  } catch (cause) {
    if (cause instanceof DOMException && cause.name === 'AbortError') throw cause;
    throw new ApiError({ status: 0, title: 'Sunucuya ulaşılamadı', code: NETWORK_ERROR_CODE });
  }

  const text = response.status === 204 ? '' : await response.text();
  let body: unknown = undefined;
  if (text) {
    try {
      body = JSON.parse(text);
    } catch {
      body = undefined;
    }
  }

  if (!response.ok) throw ApiError.fromProblem(response.status, body);
  return { data: body, status: response.status, headers: response.headers } as T;
}

/** Orval'ın üretilen hook'larda hata tipi olarak kullandığı tip (mutator hatada daima ApiError fırlatır). */
// Orval ErrorType<E> imzasını bekler; E (ApiProblem) ne olursa olsun çalışma zamanındaki hata ApiError'dır.
export type ErrorType<E> = E extends unknown ? ApiError : never;

export default apiFetch;
