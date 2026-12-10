import {
  secureStoreData,
  secureStoreFailures,
  secureStoreGate,
  secureStoreMock,
} from './src/test/secureStoreMock';
import { accessTokenStore, setSessionExpiredHandler } from './src/api/session';

jest.mock(
  'expo-secure-store',
  () => jest.requireActual('./src/test/secureStoreMock').secureStoreMock,
);
jest.mock(
  'react-native-safe-area-context',
  () => jest.requireActual('react-native-safe-area-context/jest/mock').default,
);

beforeEach(() => {
  secureStoreData.clear();
  secureStoreFailures.setItem = 0;
  secureStoreFailures.getItem = 0;
  secureStoreGate.writes = null;
  Object.values(secureStoreMock).forEach((fn) => fn.mockClear());
  accessTokenStore.set(null);
  setSessionExpiredHandler(null);
});
