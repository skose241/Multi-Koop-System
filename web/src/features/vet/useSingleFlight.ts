import { useRef } from 'react';

/**
 * Senkron çift gönderim kilidi: aynı olaydaki ikinci tetikleme (çift tıklama/Enter) state güncellemesini
 * beklemeden engellenir. `fn` sürerken gelen çağrılar undefined döner.
 */
export function useSingleFlight() {
  const inFlight = useRef(false);
  return async <T>(fn: () => Promise<T>): Promise<T | undefined> => {
    if (inFlight.current) return undefined;
    inFlight.current = true;
    try {
      return await fn();
    } finally {
      inFlight.current = false;
    }
  };
}
