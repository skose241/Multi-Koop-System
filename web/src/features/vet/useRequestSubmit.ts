import { useRef, useState } from 'react';
import { ApiError } from '../../api/errors';
import { newClientId } from '../milk/ids';

/**
 * Idempotent gönderim anahtarı (requestId) yaşam döngüsü + çift gönderim kilidi.
 * - requestId form açılınca üretilir; hata sonrası AYNI kalır (yeniden deneme güvenli),
 * - başarıda (`renew`) ve `client_id_conflict` durumunda yenilenir,
 * - kilit senkrondur (aynı olaydaki ikinci tetikleme, ör. çift tıklama/Enter, hiç istek atmaz).
 */
export function useRequestSubmit() {
  const [requestId, setRequestId] = useState(newClientId);
  const [pending, setPending] = useState(false);
  const inFlight = useRef(false);

  const renew = () => setRequestId(newClientId());

  /** `fn` yalnızca kilit boşsa çalışır; başka bir gönderim sürerken undefined döner. */
  const run = async <T>(fn: (requestId: string) => Promise<T>): Promise<T | undefined> => {
    if (inFlight.current) return undefined;
    inFlight.current = true;
    setPending(true);
    try {
      return await fn(requestId);
    } catch (e) {
      // Aynı kimlik başka içerikle kullanılmış: bu kimlik bir daha kullanılmaz.
      if (e instanceof ApiError && e.code === 'client_id_conflict') renew();
      throw e;
    } finally {
      inFlight.current = false;
      setPending(false);
    }
  };

  return { requestId, renew, run, pending };
}
