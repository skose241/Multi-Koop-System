import type { QueryClient } from '@tanstack/react-query';

/** Anahtarı `prefix` ile (ör. `/api/advance`) başlayan tüm sorguları geçersiz kılar; açık olanlar hemen yenilenir. */
export function invalidateByPrefix(client: QueryClient, prefix: string): Promise<void> {
  return client.invalidateQueries({
    predicate: (q) => typeof q.queryKey[0] === 'string' && q.queryKey[0].startsWith(prefix),
  });
}
