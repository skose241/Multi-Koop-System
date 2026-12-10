import { configure } from '@testing-library/react-native';
import {
  secureStoreData,
  secureStoreFailures,
  secureStoreGate,
  secureStoreMock,
} from './src/test/secureStoreMock';
import { accessTokenStore, sessionEpoch, setSessionExpiredHandler } from './src/api/session';

jest.mock(
  'expo-secure-store',
  () => jest.requireActual('./src/test/secureStoreMock').secureStoreMock,
);
// react-native-gifted-charts, bileşen kapandıktan sonra da süren iç animasyon zamanlayıcıları başlatır
// (BarChart: etiketler için 500 ms'lik Animated.timing; temizlenmez) ve Jest ortamı kapandıktan sonra hata
// verir. Grafikler testte düz bileşenle değiştirilir; çizilen veri `BarChart.mock.calls` ile doğrulanır.
jest.mock('react-native-gifted-charts', () => ({
  BarChart: jest.fn(() => null),
  LineChart: jest.fn(() => null),
}));
jest.mock('@react-native-community/netinfo', () =>
  jest.requireActual('@react-native-community/netinfo/jest/netinfo-mock.js'),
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
  // Önceki testten kalan uçuştaki istekler yeni testin belirteçlerini/deposunu etkilemesin.
  sessionEpoch.bump();
  accessTokenStore.set(null);
  setSessionExpiredHandler(null);
});

// Ekranlar çoklu sorgu ve gezinme içerir; yavaş CI makinelerinde 1 sn yetmeyebilir.
configure({ asyncUtilTimeout: 8000 });
