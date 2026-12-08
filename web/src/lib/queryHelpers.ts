import type { QueryClient } from '@tanstack/react-query';

/** Orval sorgu anahtarları `/api/...` yoluyla başlar; verilen önekle başlayan tüm sorguları geçersiz kılar. */
export function invalidateByPrefix(client: QueryClient, prefix: string): Promise<void> {
  return client.invalidateQueries({
    predicate: (q) => typeof q.queryKey[0] === 'string' && q.queryKey[0].startsWith(prefix),
  });
}
