import { useRef } from 'react';
import { newClientId } from '../milk/ids';

/**
 * Anahtara göre idempotent gönderim kimlikleri (ör. her avans için ödeme kimliği). Kimlik, pencere kapanıp
 * açılsa bile korunur; böylece yanıtı kaybolan bir ödeme tekrar denendiğinde sunucu aynı kimliği tanır
 * (`alreadyExisted`). Başarıda ya da kimlik çakışmasında `renew` ile atılır.
 */
export function useKeyedRequestIds() {
  const ids = useRef(new Map<string, string>());
  return {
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
  };
}

export type KeyedRequestIds = ReturnType<typeof useKeyedRequestIds>;
