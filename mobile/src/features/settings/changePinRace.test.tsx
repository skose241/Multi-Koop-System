import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, render, screen, waitFor } from '@testing-library/react-native';
import { AuthProvider, useAuth } from '../../auth/AuthContext';
import { endSession } from '../../api/client';
import { accessTokenStore, sessionEpoch } from '../../api/session';
import { json, mockFetch, tokens } from '../../test/fetchMock';
import { press, renderApp, typeInto } from '../../test/renderApp';
import { secureStoreData } from '../../test/secureStoreMock';

const REFRESH_KEY = 'mk_refresh_token';
const TC = '10000000146';
const PIN = '482913';

const meOk = () =>
  json(200, { userId: 'u1', fullName: 'Test Çiftçi', householdId: 'h1', permissions: [] });

function gate() {
  let open!: () => void;
  const promise = new Promise<void>((r) => (open = r));
  return { promise, open };
}

/** Ayarlar > PIN değiştir formunu doldurup gönderir; change-pin isteği yoldayken `during` çalışır. */
async function startChange(routes: Parameters<typeof mockFetch>[0]) {
  secureStoreData.set(REFRESH_KEY, 'refresh-0');
  const api = mockFetch({
    'POST /api/auth/refresh': () => json(200, tokens('1')),
    'GET /api/me': meOk,
    'GET /api/notifications': () =>
      json(200, { items: [], page: 1, pageSize: 20, totalCount: 0, unreadCount: 0 }),
    'GET /api/prices/items': () => json(200, []),
    ...routes,
  });
  await renderApp();
  await screen.findByText('Merhaba, Test Çiftçi');
  await press('Ayarlar');
  await press('PIN değiştir');
  await typeInto('Şimdiki PIN', PIN);
  await typeInto('Yeni PIN (6 haneli)', '739105');
  await typeInto('Yeni PIN (tekrar)', '739105');
  await press("PIN'i değiştir");
  return api;
}

describe('PIN değişimi yoldayken oturum değişirse yanıt belirteç yazmaz', () => {
  it('(a) zorla çıkış: yanıt gelince depoda ve bellekte belirteç yok, oturum dirilmez', async () => {
    const held = gate();
    const api = await startChange({
      'POST /api/auth/change-pin': async () => {
        await held.promise;
        return json(200, tokens('2', { deviceToken: 'device-2' }));
      },
    });
    await waitFor(() => expect(api.count('POST /api/auth/change-pin')).toBe(1));
    expect(endSession(sessionEpoch.get())).toBe(true);
    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    held.open();
    await new Promise((r) => setTimeout(r, 100));

    expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
    expect(secureStoreData.has('mk_device_token')).toBe(false);
    expect(accessTokenStore.get()).toBeNull();
    expect(screen.getByLabelText('Giriş yap')).toBeTruthy();
    expect(screen.queryByText("PIN'iniz değiştirildi.")).toBeNull();
  });

  it('(b) çıkış + başka kullanıcı girişi: eski kullanıcının belirteci yeni oturumun üstüne yazılmaz', async () => {
    const held = gate();
    const api = await startChange({
      'POST /api/auth/change-pin': async () => {
        await held.promise;
        return json(200, tokens('OLD'));
      },
      'POST /api/auth/login': () => json(200, tokens('NEW')),
    });
    await waitFor(() => expect(api.count('POST /api/auth/change-pin')).toBe(1));
    endSession(sessionEpoch.get());
    await screen.findByLabelText('Giriş yap');
    await typeInto('TC kimlik no', TC);
    await typeInto('PIN (6 haneli)', PIN);
    await press('Giriş yap');
    expect(await screen.findByText('Merhaba, Test Çiftçi')).toBeTruthy();
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-NEW');

    held.open();
    await new Promise((r) => setTimeout(r, 100));
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-NEW');
    expect(accessTokenStore.get()).toBe('access-NEW');
    expect(screen.queryByText("PIN'iniz değiştirildi.")).toBeNull();
  });

  it('(c) normal çıkış (sunucuya logout) değişimle kesişirse de eski yanıt yazılmaz', async () => {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    const api = mockFetch({
      'POST /api/auth/refresh': () => json(200, tokens('1')),
      'GET /api/me': meOk,
      'POST /api/auth/logout': () => new Response(null, { status: 204 }),
    });
    let auth!: ReturnType<typeof useAuth>;
    function Probe() {
      auth = useAuth();
      return null;
    }
    const client = new QueryClient();
    render(
      <QueryClientProvider client={client}>
        <AuthProvider>
          <Probe />
        </AuthProvider>
      </QueryClientProvider>,
    );
    await waitFor(() => expect(auth.status).toBe('authenticated'));

    const epochAtStart = sessionEpoch.get(); // PIN değişimi başlarken alınır
    await act(async () => {
      expect(await auth.signOut()).toBe(true); // change-pin yanıtı yoldayken kullanıcı çıkış yapar
    });
    expect(api.count('POST /api/auth/logout')).toBe(1);
    let written = true;
    await act(async () => {
      written = await auth.replaceTokens(tokens('OLD'), epochAtStart); // geç gelen yanıt
    });
    expect(written).toBe(false);
    expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
    expect(accessTokenStore.get()).toBeNull();
    expect(auth.status).toBe('anonymous');
  });
});
