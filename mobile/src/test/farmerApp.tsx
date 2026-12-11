import { fireEvent, screen, waitFor } from '@testing-library/react-native';
import { secureStoreData } from './secureStoreMock';
import { json, mockFetch, tokens } from './fetchMock';
import { renderApp } from './renderApp';

type Routes = Parameters<typeof mockFetch>[0];

export const ALL_PERMS = [
  'Milk.Record.View.Own',
  'Ledger.View.Own',
  'Vet.Animals.View.Own',
  'Vet.Records.View.Own',
];

/** Date dışındaki tüm zamanlayıcılar gerçek kalır; yalnızca "şimdi" sabitlenir. */
export function freezeDate(iso: string) {
  jest.useFakeTimers({
    now: new Date(iso),
    advanceTimers: true,
    doNotFake: [
      'setTimeout',
      'clearTimeout',
      'setInterval',
      'clearInterval',
      'setImmediate',
      'clearImmediate',
      'nextTick',
      'queueMicrotask',
      'requestAnimationFrame',
      'cancelAnimationFrame',
      'requestIdleCallback',
      'cancelIdleCallback',
      'performance',
      'hrtime',
    ],
  });
}

export const me = (permissions: string[] = ALL_PERMS, householdId: string | null = 'h1') => ({
  userId: 'u1',
  fullName: 'Test Çiftçi',
  householdId,
  permissions,
});

export const emptyPage = { items: [], page: 1, pageSize: 20, totalCount: 0, unreadCount: 0 };

/** Oturumu açık uygulama: refresh geçerli, /api/me verilen izinlerle döner; diğer uçlar `routes` ile. */
export async function renderFarmerApp(
  routes: Routes,
  options: { permissions?: string[]; householdId?: string | null } = {},
) {
  secureStoreData.set('mk_refresh_token', 'refresh-0');
  const api = mockFetch({
    'POST /api/auth/refresh': () => json(200, tokens('1')),
    'GET /api/me': () =>
      json(
        200,
        me(
          options.permissions ?? ALL_PERMS,
          options.householdId === undefined ? 'h1' : options.householdId,
        ),
      ),
    'GET /api/notifications': () => json(200, emptyPage),
    'GET /api/prices/items': () => json(200, []),
    ...routes,
  });
  await renderApp();
  await screen.findByText('Merhaba, Test Çiftçi');
  return api;
}

/** Hedef ekranlarda yalnızca o ekranda görünen sabit metinler (ekran başlığı yerine; başlık çubuğu testte çizilmez). */
export const SCREEN_MARK = {
  ledger: 'Önceki dönem',
  milk: 'Önceki ay',
  notifications: 'Tümünü okundu işaretle',
  animals: 'Veteriner ücreti süt kazancından kesilmez; veterinere elden ödenir.',
  prices: /Fiyat kalemi yok.|Güncel fiyat/,
} as const;

/**
 * Ana sayfa kartına TEK kez dokunur (kart yükleniyor olsa da) ve DOĞRU ekranın açıldığını doğrular
 * (`expected`: hedef ekranda görünen sabit metin). İlk dokunuş kaybolursa test hata verir, gizlenmez.
 */
export async function openFromHome(label: string | RegExp, expected: string | RegExp) {
  await fireEvent.press(await screen.findByLabelText(label));
  await waitFor(() => expect(screen.queryByText('Merhaba, Test Çiftçi')).toBeNull());
  expect(await screen.findByText(expected)).toBeTruthy();
}
