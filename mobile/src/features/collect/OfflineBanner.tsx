import { useAuth } from '../../auth/AuthContext';
import { Notice } from '../../components/Notice';
import { useOffline } from '../../offline/OfflineContext';
import { CLOCK_WARNING } from './labels';

/** İnternetsiz toplama modunda (ya da ağ yokken) üstte görünen şerit. */
export function OfflineBanner() {
  const { status, onlineReady } = useAuth();
  const { online, clockIssue } = useOffline();
  const clock = clockIssue ? <Notice kind="error">{CLOCK_WARNING}</Notice> : null;
  if (status === 'offline' && onlineReady) {
    return (
      <>
        {clock}
        <Notice kind="info">
          Bağlantı geldi. Yazdığınız kayıt kaydedilince uygulama normal haline döner.
        </Notice>
      </>
    );
  }
  if (status === 'offline' || !online) {
    return (
      <>
        {clock}
        <Notice kind="info">İnternet yok. Kayıtlar telefonda saklanıyor.</Notice>
      </>
    );
  }
  return clock;
}
