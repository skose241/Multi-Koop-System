import { useMemo, useRef } from 'react';
import { newClientId } from '../offline/uuid';

/** Anahtara göre kimlikler (ör. her avans için ödeme kimliği); pencere kapanıp açılsa da korunur. */
export function useKeyedRequestIds() {
  const ids = useRef(new Map<string, string>());
  return useMemo(
    () => ({
      get(key: string): string {
        let id = ids.current.get(key);
        if (!id) {
          id = newClientId();
          ids.current.set(key, id);
        }
        return id;
      },
      renew(key: string): void {
        ids.current.delete(key);
      },
    }),
    [],
  );
}
