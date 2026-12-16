import { useQueryClient } from '@tanstack/react-query';
import type { NotificationResponse } from 'expo-notifications';
import { useCallback, useEffect, useRef, useState } from 'react';
import { AppState } from 'react-native';
import { markNotificationRead } from '../api/generated/endpoints/bildirimler/bildirimler';
import { useAuth } from '../auth/AuthContext';
import { invalidateNotifications } from '../features/notifications/invalidate';
import { isAdvanceType, notificationTarget } from '../features/notifications/notificationTypes';
import { ADVANCE_PREFIX } from '../features/advance/advanceQueries';
import { invalidateByPrefix } from '../lib/invalidate';
import { navigationRef } from '../navigation/navigationRef';
import { pushNative } from './native';
import { lastPushState, registerPush } from './register';

interface Tap {
  type: string;
  notificationId: string | null;
}

const NAVIGATION_POLL_MS = 100;

function tapOf(response: NotificationResponse): Tap {
  const data = response.notification.request.content.data ?? {};
  return {
    type: typeof data.type === 'string' ? data.type : '',
    notificationId: typeof data.notificationId === 'string' ? data.notificationId : null,
  };
}

/** Push'un uygulama içindeki tek yeri: kayıt, gelen bildirim ve bildirime dokunma. Görünen bir şey çizmez. */
export function PushManager() {
  const { status, me, hasPermission } = useAuth();
  const client = useQueryClient();
  const [tap, setTap] = useState<Tap | null>(null);
  const handled = useRef(new Set<string>());
  const userId = status === 'authenticated' ? (me?.userId ?? null) : null;

  const onResponse = useCallback((response: NotificationResponse | null) => {
    if (!response) return;
    const id = response.notification.request.identifier;
    if (handled.current.has(id)) return; // açılışta hem "son yanıt" hem olay gelebilir
    handled.current.add(id);
    setTap(tapOf(response));
    void pushNative()
      ?.notifications.clearLastNotificationResponseAsync()
      .catch(() => undefined);
  }, []);

  useEffect(() => {
    const native = pushNative();
    if (!native) return;
    const n = native.notifications;
    n.setNotificationHandler({
      handleNotification: () =>
        Promise.resolve({
          shouldShowBanner: true,
          shouldShowList: true,
          shouldPlaySound: true,
          shouldSetBadge: false,
        }),
    });
    const received = n.addNotificationReceivedListener((notification) => {
      void invalidateNotifications(client);
      // Avans durumu değişti: açık ekranlardaki talep listesi de sunucudan tazelenir.
      const type = notification.request.content.data?.type;
      if (typeof type === 'string' && isAdvanceType(type))
        void invalidateByPrefix(client, ADVANCE_PREFIX);
    });
    const tapped = n.addNotificationResponseReceivedListener(onResponse);
    n.getLastNotificationResponseAsync()
      .then(onResponse)
      .catch(() => undefined);
    return () => {
      received.remove();
      tapped.remove();
    };
  }, [client, onResponse]);

  // Kayıt: oturum doğrulanınca; başarısızsa uygulama öne geldikçe; telefonun belirteci yenilenince.
  useEffect(() => {
    const native = pushNative();
    if (!userId || !native) return;
    void registerPush({ ask: true });
    const app = AppState.addEventListener('change', (s) => {
      if (s !== 'active') return;
      void invalidateNotifications(client);
      const state = lastPushState();
      if (state === 'failed' || state === 'denied') void registerPush({ ask: false });
    });
    const token = native.notifications.addPushTokenListener(() => {
      if (lastPushState() !== null) void registerPush({ ask: false });
    });
    return () => {
      app.remove();
      token.remove();
    };
  }, [userId, client]);

  // Çıkışta önceki kişinin bildirimleri telefonun bildirim çubuğunda kalmasın.
  useEffect(() => {
    if (status !== 'anonymous') return;
    void pushNative()
      ?.notifications.dismissAllNotificationsAsync()
      .catch(() => undefined);
  }, [status]);

  // Dokunulan bildirim, oturum ve ekranlar hazır olunca açılır (kapalıyken dokunulduysa açılıştan sonra).
  useEffect(() => {
    if (!tap || !userId) return;
    const open = () => {
      if (!navigationRef.isReady() || !navigationRef.getRootState()?.routeNames?.includes('Home')) {
        return false;
      }
      setTap(null);
      // Avans bildirimine dokunuldu: önbellekteki eski talep durumu kalmasın, ekran taze veriyle açılsın.
      if (isAdvanceType(tap.type)) void invalidateByPrefix(client, ADVANCE_PREFIX);
      const target = notificationTarget(tap.type, hasPermission);
      if (target?.screen === 'Animals') navigationRef.navigate('Animals', target.params);
      else navigationRef.navigate(target?.screen ?? 'Notifications');
      if (tap.notificationId) {
        markNotificationRead(tap.notificationId)
          .then(() => invalidateNotifications(client))
          .catch(() => undefined);
      }
      return true;
    };
    if (open()) return;
    const timer = setInterval(() => {
      if (open()) clearInterval(timer);
    }, NAVIGATION_POLL_MS);
    return () => clearInterval(timer);
  }, [tap, userId, hasPermission, client]);

  return null;
}
