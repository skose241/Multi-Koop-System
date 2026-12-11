import NetInfo from '@react-native-community/netinfo';
import { focusManager, onlineManager } from '@tanstack/react-query';
import { AppState } from 'react-native';

/**
 * Uygulama öne gelince ve bağlantı dönünce bayat sorgular yenilensin diye TanStack Query'ye
 * AppState (odak) ve NetInfo (çevrimiçi) olaylarını bağlar. Dönen işlev dinleyicileri kaldırır.
 */
export function setupQueryLifecycle(): () => void {
  focusManager.setEventListener((handleFocus) => {
    const sub = AppState.addEventListener('change', (state) => handleFocus(state === 'active'));
    return () => sub.remove();
  });
  onlineManager.setEventListener((setOnline) =>
    NetInfo.addEventListener((state) => {
      if (!state) return;
      setOnline(state.isConnected !== false && state.isInternetReachable !== false);
    }),
  );
  return () => {
    focusManager.setEventListener(() => () => undefined);
    onlineManager.setEventListener(() => () => undefined);
  };
}
