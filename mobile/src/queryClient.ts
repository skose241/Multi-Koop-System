import { QueryClient } from '@tanstack/react-query';
import { ApiError } from './api/errors';

/**
 * Önbellek yalnızca bellektedir (diske yazılmaz). Mutasyonlar (PIN/OTP gibi gizli değişkenler taşır)
 * tamamlanır tamamlanmaz bellekten atılır (`gcTime: 0`).
 */
export function createQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        refetchOnWindowFocus: false,
        // 4xx hataları tekrar denemekle düzelmez.
        retry: (count, error) =>
          !(error instanceof ApiError && error.status >= 400 && error.status < 500) && count < 2,
      },
      mutations: { gcTime: 0, retry: false },
    },
  });
}
