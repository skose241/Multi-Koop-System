import { act, fireEvent, screen, waitFor } from '@testing-library/react-native';
import NetInfo from '@react-native-community/netinfo';
import { getOfflineStore } from '../offline/store';
import type { PackageData } from '../offline/types';
import { secureStoreData } from './secureStoreMock';
import { json, mockFetch, tokens } from './fetchMock';
import { makePackage, newRow } from './offlineHarness';
import { renderApp } from './renderApp';
import { COLLECTOR_PERMS, packageDto } from './collectFixtures';
import { me } from './farmerApp';

type Routes = Parameters<typeof mockFetch>[0];

export const collectorMe = (householdId: string | null = null) => me(COLLECTOR_PERMS, householdId);

/** Oturumu açık süt toplayıcı: refresh geçerli, /api/me toplayıcı izniyle döner, paket indirilir. */
export async function renderCollectorApp(
  routes: Routes = {},
  options: { householdId?: string | null; packageBody?: Record<string, unknown> } = {},
) {
  secureStoreData.set('mk_refresh_token', 'refresh-0');
  const api = mockFetch({
    'POST /api/auth/refresh': () => json(200, tokens('1')),
    'GET /api/me': () => json(200, collectorMe(options.householdId ?? null)),
    'GET /api/milk/collector-package': () => json(200, packageDto(options.packageBody)),
    'GET /api/notifications': () =>
      json(200, { items: [], page: 1, pageSize: 20, totalCount: 0, unreadCount: 0 }),
    'GET /api/prices/items': () => json(200, []),
    ...routes,
  });
  await renderApp();
  await screen.findByText('Merhaba, Test Çiftçi');
  return api;
}

/** Telefona daha önce giriş yapmış toplayıcı: profil + hane listesi (+ varsa kuyruk) yerelde durur. */
export async function seedOfflineCollector(
  opts: { pkg?: Partial<PackageData>; rows?: Parameters<typeof newRow>[0][] } = {},
) {
  const repo = await getOfflineStore();
  await repo.saveProfile('u1', 'Test Çiftçi', '2026-12-10T08:00:00Z');
  await repo.savePackage('u1', makePackage(opts.pkg));
  for (const r of opts.rows ?? []) await repo.insertQueue(newRow({ userId: 'u1', ...r }));
  return repo;
}

/** NetInfo'ya "bağlantı geldi" olayı gönderir. */
export async function emitNetInfo(isConnected: boolean) {
  const mock = NetInfo.addEventListener as jest.Mock;
  await act(async () => {
    for (const [listener] of mock.mock.calls as [(s: unknown) => void][]) {
      listener({ isConnected, isInternetReachable: isConnected });
    }
  });
}

export async function openCollectList() {
  await fireEvent.press(await screen.findByLabelText(/^Süt toplama\./));
  await screen.findByText('Gün');
}

export const typeKg = async (text: string, testID = 'kg-input') =>
  fireEvent.changeText(await screen.findByTestId(testID), text);

export const tap = async (label: string | RegExp) =>
  fireEvent.press(await screen.findByLabelText(label));

export { waitFor, screen };
