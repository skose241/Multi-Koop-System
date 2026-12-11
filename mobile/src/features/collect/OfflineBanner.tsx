import { useAuth } from '../../auth/AuthContext';
import { Notice } from '../../components/Notice';
import { useOffline } from '../../offline/OfflineContext';

/** İnternetsiz toplama modunda (ya da ağ yokken) üstte görünen şerit. */
export function OfflineBanner() {
  const { status, onlineReady } = useAuth();
  const { online } = useOffline();
  if (status === 'offline' && onlineReady) {
    return (
      <Notice kind="info">
        Bağlantı geldi. Yazdığınız kayıt kaydedilince uygulama normal haline döner.
      </Notice>
    );
  }
  if (status === 'offline' || !online) {
    return <Notice kind="info">İnternet yok. Kayıtlar telefonda saklanıyor.</Notice>;
  }
  return null;
}
