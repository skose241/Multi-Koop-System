/** Geliştirmede (Metro, `adb reverse tcp:5080 tcp:5080`) kullanılan varsayılan API adresi. */
export const DEV_DEFAULT_API_URL = 'http://localhost:5080';

export class ApiConfigError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'ApiConfigError';
  }
}

/**
 * API taban adresini kurallara göre çözer (saf işlev; test edilebilir).
 * - Geliştirme: değişken yoksa/boşsa varsayılan `http://localhost:5080`; verilmişse http/https kabul edilir.
 * - Üretim: `EXPO_PUBLIC_API_BASE_URL` zorunludur ve `https://` ile başlamalıdır; aksi halde hata fırlatır.
 * Sondaki `/` işaretleri atılır.
 */
export function resolveApiBaseUrl(configured: string | undefined, isDev: boolean): string {
  const value = configured?.trim() ?? '';
  if (value === '') {
    if (isDev) return DEV_DEFAULT_API_URL;
    throw new ApiConfigError(
      'EXPO_PUBLIC_API_BASE_URL tanımlı değil. Üretim derlemesinde API adresi (https://...) zorunludur.',
    );
  }
  if (!/^https?:\/\/[^\s/]+/i.test(value)) {
    throw new ApiConfigError('EXPO_PUBLIC_API_BASE_URL geçerli bir http(s) adresi olmalıdır.');
  }
  if (!isDev && !/^https:\/\//i.test(value)) {
    throw new ApiConfigError('Üretim derlemesinde API adresi https:// ile başlamalıdır.');
  }
  return value.replace(/\/+$/, '');
}

let cached: string | null = null;

/** Çalışma zamanı adresi. `process.env.EXPO_PUBLIC_*` Metro tarafından derleme anında gömülür. */
export function getApiBaseUrl(): string {
  cached ??= resolveApiBaseUrl(process.env.EXPO_PUBLIC_API_BASE_URL, __DEV__);
  return cached;
}

/** Açılışta yapılandırma hatasını erken yakalamak için: hata varsa mesajını döner. */
export function checkApiConfig(): string | null {
  try {
    getApiBaseUrl();
    return null;
  } catch (e) {
    return e instanceof Error ? e.message : 'API adresi geçersiz.';
  }
}
