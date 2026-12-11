import type { QueryClient } from '@tanstack/react-query';

/** `/api/notifications` ile başlayan tüm sorguları (liste + ana sayfa sayacı) geçersiz kılar. */
export function invalidateNotifications(client: QueryClient): Promise<void> {
  return client.invalidateQueries({
    predicate: (q) =>
      typeof q.queryKey[0] === 'string' && q.queryKey[0].startsWith('/api/notifications'),
  });
}
