import { registerPushDevice } from '../api/generated/endpoints/bildirimler/bildirimler';
import { accessTokenStore } from '../api/session';
import { tokenStorage } from '../api/tokenStorage';
import { pushNative, type PushNative } from './native';

/** Sunucu push'ları bu kanala gönderir (ExpoPushSender); kanal yoksa Android bildirimi göstermez. */
export const CHANNEL_ID = 'default';

/** `on`: kayıtlı. `denied`: telefon izni yok. `failed`: ağ/sunucu (sonra denenir). `unavailable`: bu kurulumda push yok. */
export type PushState = 'on' | 'denied' | 'failed' | 'unavailable';

async function ensurePermission({ notifications }: PushNative, ask: boolean): Promise<boolean> {
  // Android 13+: izin penceresi ancak en az bir kanal varsa çıkar.
  await notifications.setNotificationChannelAsync(CHANNEL_ID, {
    name: 'Bildirimler',
    importance: notifications.AndroidImportance.DEFAULT,
  });
  const current = await notifications.getPermissionsAsync();
  if (current.granted) return true;
  if (!ask || !current.canAskAgain) return false;
  return (await notifications.requestPermissionsAsync()).granted;
}

async function run(ask: boolean): Promise<PushState> {
  const native = pushNative();
  if (!native) return 'unavailable';
  try {
    if (!(await ensurePermission(native, ask))) return 'denied';
    const pushToken = (
      await native.notifications.getExpoPushTokenAsync({ projectId: native.projectId })
    ).data;
    const deviceToken = await tokenStorage.getDevice();
    if (!deviceToken || !accessTokenStore.get()) return 'failed'; // oturum bu arada bitti
    return (await registerPushDevice({ pushToken, deviceToken })).data.registered ? 'on' : 'failed';
  } catch {
    return 'failed'; // push en iyi çabadır: uygulamanın çalışmasını etkilemez
  }
}

let queue: Promise<unknown> = Promise.resolve();
let last: PushState | null = null;

/** Son kaydın sonucu (kaydı kim başlattıysa: giriş, PIN değişimi, belirteç yenilenmesi); henüz sonuç yoksa null. */
export const lastPushState = () => last;

/**
 * Telefonu push için sunucuya kaydeder. Çağrılar sıraya girer: son çağrı, o anki oturumun belirteçlerini kullanır
 * (PIN değişince cihaz belirteci de değişir, yeniden kayıt gerekir).
 */
export function registerPush(options: { ask: boolean }): Promise<PushState> {
  const next = queue.then(async () => (last = await run(options.ask)));
  queue = next;
  return next;
}
