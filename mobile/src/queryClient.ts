import { QueryClient } from '@tanstack/react-query';
import { ApiError } from './api/errors';

/**
 * Önbellek yalnızca bellektedir (diske yazılmaz). Mutasyonlar (PIN/OTP gibi gizli değişkenler taşır)
 * tamamlanır tamamlanmaz bellekten atılır (`gcTime: 0`).
 *
 * `networkMode: 'always'`: zayıf/kopuk ağda istek bekletilmez, denenip hata verir; böylece ekranlar önceden
 * yüklenmiş veriyi "son güncelleme" uyarısıyla gösterebilir ve "tekrar dene" sunabilir. Bayat veri, uygulama öne
 * gelince ve bağlantı dönünce yenilenir (bkz. `setupQueryLifecycle`).
 */
/**
 * Ağ hatası/zaman aşımı (status 0) tekrar denenmez: kullanıcı dakikalarca "Yükleniyor" görmesin, hata + "Tekrar dene"
 * hemen çıksın (bağlantı dönünce zaten yenilenir). 4xx tekrar denemekle düzelmez. 5xx en çok 1 kez denenir.
 */
export function shouldRetryQuery(count: number, error: unknown): boolean {
  if (error instanceof ApiError) {
    if (error.status === 0) return false;
    if (error.status >= 400 && error.status < 500) return false;
  }
  return count < 1;
}

/** Testlerde zamanlayıcıları kısaltmak için: `gcTime: Infinity` gc zamanlayıcısı kurmaz, `retryDelay` bekleyişi kısaltır. */
export interface QueryClientOverrides {
  gcTime?: number;
  retryDelay?: number;
}

export function createQueryClient(overrides: QueryClientOverrides = {}): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        networkMode: 'always',
        refetchOnWindowFocus: true,
        refetchOnReconnect: true,
        retry: shouldRetryQuery,
        ...(overrides.gcTime !== undefined && { gcTime: overrides.gcTime }),
        ...(overrides.retryDelay !== undefined && { retryDelay: overrides.retryDelay }),
      },
      mutations: { gcTime: 0, retry: false, networkMode: 'always' },
    },
  });
}
