import { useCallback, useRef } from 'react';

/** Aynı gönderim bitmeden ikinci dokunuşu yok sayar (ekran yeniden çizilmeden gelen çift dokunuşlar dahil). */
export function useSubmitGuard() {
  const busy = useRef(false);
  return useCallback(async <T>(fn: () => Promise<T>): Promise<T | undefined> => {
    if (busy.current) return undefined;
    busy.current = true;
    try {
      return await fn();
    } finally {
      busy.current = false;
    }
  }, []);
}
