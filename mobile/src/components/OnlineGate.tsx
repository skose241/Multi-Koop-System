import { useOffline } from '../offline/OfflineContext';
import { Notice } from './Notice';

/** Ağ var mı (NetInfo). Bilinmiyorsa var sayılır; istek yine de ağ hatasıyla düşerse ekran bunu ayrıca söyler. */
export function useOnline(): boolean {
  return useOffline().online;
}

/**
 * İnternet gerektiren çalışan ekranları (veresiye, avans ödemesi) için uyarı. Bu ekranlar internetsiz çalışmaz:
 * gönderme kapalıdır ve hiçbir şey telefona kuyruğa alınmaz.
 */
export function OfflineNotice({ online }: { online: boolean }) {
  if (online) return null;
  return (
    <Notice kind="error">
      İnternet yok. Bu işlem internet olmadan yapılamaz; hiçbir şey kaydedilmez. Bağlantı gelince
      tekrar deneyin.
    </Notice>
  );
}
