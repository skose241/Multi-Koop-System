import Constants from 'expo-constants';
import { isRunningInExpoGo } from 'expo';

export type NotificationsModule = typeof import('expo-notifications');

export interface PushNative {
  notifications: NotificationsModule;
  projectId: string;
}

let cached: PushNative | null | undefined;

/**
 * Push altyapısı; bu kurulumda yoksa null. Expo Go (Android) uzaktan push desteklemez ve modül orada yüklenirken bile
 * hata verir, bu yüzden yalnızca kendi derlememizde yüklenir.
 */
export function pushNative(): PushNative | null {
  if (cached !== undefined) return cached;
  const projectId: unknown =
    Constants.expoConfig?.extra?.eas?.projectId ?? Constants.easConfig?.projectId;
  if (isRunningInExpoGo() || typeof projectId !== 'string' || !projectId) return (cached = null);
  return (cached = {
    // eslint-disable-next-line @typescript-eslint/no-require-imports
    notifications: require('expo-notifications') as NotificationsModule,
    projectId,
  });
}
