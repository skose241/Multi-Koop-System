import { createNavigationContainerRef } from '@react-navigation/native';
import type { AppStackParamList } from './types';

/** Ekran dışından gezinme (bildirime dokunma). Yalnızca oturum açıkken kullanılır. */
export const navigationRef = createNavigationContainerRef<AppStackParamList>();
