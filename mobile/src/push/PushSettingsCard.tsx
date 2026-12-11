import { useEffect, useState } from 'react';
import { AppState, Linking } from 'react-native';
import { BigButton } from '../components/BigButton';
import { Notice } from '../components/Notice';
import { pushNative } from './native';

/** Ayarlar: telefon bildirim izni kapalıysa söyler ve telefon ayarını açar. İzin varsa hiçbir şey göstermez. */
export function PushSettingsCard() {
  const [denied, setDenied] = useState(false);
  useEffect(() => {
    const native = pushNative();
    if (!native) return;
    let active = true;
    const check = () => {
      native.notifications
        .getPermissionsAsync()
        .then((p) => active && setDenied(!p.granted))
        .catch(() => undefined);
    };
    check();
    const sub = AppState.addEventListener('change', (s) => s === 'active' && check());
    return () => {
      active = false;
      sub.remove();
    };
  }, []);

  if (!denied) return null;
  return (
    <>
      <Notice kind="info">
        Bildirimler kapalı. Yeni süt kaydı ve uyarılar yalnızca uygulamayı açınca görünür.
      </Notice>
      <BigButton mode="outlined" onPress={() => void Linking.openSettings()}>
        Bildirimleri aç
      </BigButton>
    </>
  );
}
