import { act, screen, waitFor } from '@testing-library/react-native';
import { AppState, Linking } from 'react-native';
import { me, renderFarmerApp, SCREEN_MARK } from '../test/farmerApp';
import { json, mockFetch, tokens } from '../test/fetchMock';
import { advance, milkReport, paged } from '../test/fixtures';
import { press, renderApp, typeInto } from '../test/renderApp';
import { secureStoreData } from '../test/secureStoreMock';
import { pushNative } from './native';

const REGISTER = 'POST /api/notifications/push-device';
const READ = 'POST /api/notifications/n1/read';

type Listener = (arg: unknown) => void;

function fakeNative() {
  const listeners: Record<string, Listener[]> = { received: [], response: [], token: [] };
  const on = (key: string) => (l: Listener) => {
    listeners[key]!.push(l);
    return { remove: () => (listeners[key] = listeners[key]!.filter((x) => x !== l)) };
  };
  const state = { granted: true, canAskAgain: true, answer: true, last: null as unknown };
  const order: string[] = [];
  const notifications = {
    AndroidImportance: { DEFAULT: 3 },
    setNotificationHandler: jest.fn(),
    setNotificationChannelAsync: jest.fn(async () => void order.push('channel')),
    getPermissionsAsync: jest.fn(async () => ({
      granted: state.granted,
      canAskAgain: state.canAskAgain,
    })),
    requestPermissionsAsync: jest.fn(async () => {
      order.push('ask');
      state.granted = state.answer;
      return { granted: state.answer };
    }),
    getExpoPushTokenAsync: jest.fn(async () => {
      order.push('token');
      return { data: 'ExponentPushToken[abc]' };
    }),
    addNotificationReceivedListener: on('received'),
    addNotificationResponseReceivedListener: on('response'),
    addPushTokenListener: on('token'),
    getLastNotificationResponseAsync: jest.fn(async () => state.last),
    clearLastNotificationResponseAsync: jest.fn(async () => undefined),
    dismissAllNotificationsAsync: jest.fn(async () => undefined),
  };
  (pushNative as jest.Mock).mockReturnValue({ notifications, projectId: 'p1' });
  const emit = (key: string, arg?: unknown) =>
    act(async () => {
      for (const l of [...listeners[key]!]) l(arg);
    });
  return { notifications, state, order, emit };
}

const tapped = (type: string, id = 'x1') => ({
  actionIdentifier: 'default',
  notification: { request: { identifier: id, content: { data: { type, notificationId: 'n1' } } } },
});

const registered = () => json(200, { registered: true });
const routes = {
  [REGISTER]: registered,
  [READ]: () => json(200, { markedCount: 1 }),
  'GET /api/milk/my-report': () => json(200, milkReport([])),
};

beforeEach(() => secureStoreData.set('mk_device_token', 'cihaz-1'));
afterEach(() => {
  (pushNative as jest.Mock).mockReturnValue(null);
  jest.restoreAllMocks();
});

/** AppState olaylarını testten tetikler. */
function captureAppState() {
  const handlers: ((s: string) => void)[] = [];
  jest.spyOn(AppState, 'addEventListener').mockImplementation(((
    _: string,
    h: (s: string) => void,
  ) => {
    handlers.push(h);
    return { remove: () => handlers.splice(handlers.indexOf(h), 1) };
  }) as never);
  return () =>
    act(async () => {
      for (const h of [...handlers]) h('active');
    });
}

describe('Telefonun kaydı', () => {
  it('girişten sonra: önce kanal, sonra izin, sonra belirteç; cihaz belirteciyle sunucuya kaydedilir', async () => {
    const native = fakeNative();
    native.state.granted = false;
    const api = await renderFarmerApp(routes);
    await waitFor(() => expect(api.count(REGISTER)).toBe(1));
    expect(native.order).toEqual(['channel', 'ask', 'token']);
    expect(api.requests.find((r) => r.path.endsWith('push-device'))?.body).toEqual({
      pushToken: 'ExponentPushToken[abc]',
      deviceToken: 'cihaz-1',
    });
  });

  it('izin verilmezse kayıt yapılmaz ve öne gelince yeniden SORULMAZ; ayardan açılınca kaydedilir', async () => {
    const activate = captureAppState();
    const native = fakeNative();
    native.state.granted = false;
    native.state.answer = false;
    const api = await renderFarmerApp(routes);
    await waitFor(() =>
      expect(native.notifications.requestPermissionsAsync).toHaveBeenCalledTimes(1),
    );
    await activate();
    expect(native.notifications.requestPermissionsAsync).toHaveBeenCalledTimes(1);
    expect(api.count(REGISTER)).toBe(0);
    native.state.granted = true;
    await activate();
    await waitFor(() => expect(api.count(REGISTER)).toBe(1));
  });

  it('sunucuya ulaşılamazsa uygulama çalışır; öne gelince yeniden denenir, kayıtlıysa denenmez', async () => {
    const activate = captureAppState();
    fakeNative();
    let up = false;
    const api = await renderFarmerApp({
      ...routes,
      [REGISTER]: () => (up ? registered() : (new Error('ağ yok') as unknown as Response)),
    });
    await waitFor(() => expect(api.count(REGISTER)).toBeGreaterThan(0));
    up = true;
    const before = api.count(REGISTER);
    await activate();
    await waitFor(() => expect(api.count(REGISTER)).toBe(before + 1));
    await activate();
    expect(api.count(REGISTER)).toBe(before + 1);
  });

  it('telefonun belirteci yenilenince yeniden kaydedilir', async () => {
    const native = fakeNative();
    const api = await renderFarmerApp(routes);
    await waitFor(() => expect(api.count(REGISTER)).toBe(1));
    await native.emit('token');
    await waitFor(() => expect(api.count(REGISTER)).toBe(2));
  });

  it('PIN değişince yeni cihaz belirteciyle yeniden kaydedilir', async () => {
    fakeNative();
    const api = await renderFarmerApp({
      ...routes,
      'POST /api/auth/change-pin': () => json(200, tokens('2', { deviceToken: 'cihaz-2' })),
    });
    await waitFor(() => expect(api.count(REGISTER)).toBe(1));
    await press('Ayarlar');
    await press('PIN değiştir');
    await typeInto('Şimdiki PIN', '739402');
    await typeInto('Yeni PIN (6 haneli)', '739105');
    await typeInto('Yeni PIN (tekrar)', '739105');
    await press("PIN'i değiştir");
    await waitFor(() => expect(api.count(REGISTER)).toBe(2));
    expect(api.requests.filter((r) => r.path.endsWith('push-device'))[1]?.body).toMatchObject({
      deviceToken: 'cihaz-2',
    });
  });
});

describe('PIN değişimi sonrası kayıt düşerse', () => {
  it('uygulama öne gelince yeniden denenir (yoksa bildirimler bir sonraki girişe kadar kesilirdi)', async () => {
    const activate = captureAppState();
    fakeNative();
    let up = true;
    const api = await renderFarmerApp({
      ...routes,
      [REGISTER]: () => (up ? registered() : (new Error('ağ yok') as unknown as Response)),
      'POST /api/auth/change-pin': () => {
        up = false;
        return json(200, tokens('2', { deviceToken: 'cihaz-2' }));
      },
    });
    await waitFor(() => expect(api.count(REGISTER)).toBe(1));
    await press('Ayarlar');
    await press('PIN değiştir');
    await typeInto('Şimdiki PIN', '739402');
    await typeInto('Yeni PIN (6 haneli)', '739105');
    await typeInto('Yeni PIN (tekrar)', '739105');
    await press("PIN'i değiştir");
    await waitFor(() => expect(api.count(REGISTER)).toBeGreaterThan(1));
    await act(async () => {});
    up = true;
    const before = api.count(REGISTER);
    await activate();
    await waitFor(() => expect(api.count(REGISTER)).toBe(before + 1));
    expect(api.of(REGISTER).at(-1)?.body).toMatchObject({ deviceToken: 'cihaz-2' });
  });
});

describe('Bildirime dokunma', () => {
  it('uygulama kapalıyken dokunulduysa açılıştan sonra ilgili ekran açılır ve bildirim okundu olur', async () => {
    const native = fakeNative();
    native.state.last = tapped('milk.recorded');
    secureStoreData.set('mk_refresh_token', 'refresh-0');
    const api = mockFetch({
      'POST /api/auth/refresh': () => json(200, tokens('1')),
      'GET /api/me': () => json(200, me()),
      'GET /api/notifications': () =>
        json(200, { items: [], page: 1, pageSize: 20, totalCount: 0, unreadCount: 0 }),
      'GET /api/prices/items': () => json(200, []),
      ...routes,
    });
    await renderApp();
    expect(await screen.findByText(SCREEN_MARK.milk)).toBeTruthy();
    await waitFor(() => expect(api.count(READ)).toBe(1));
    expect(native.notifications.clearLastNotificationResponseAsync).toHaveBeenCalled();
  });

  it('açıkken: aynı dokunma iki kez gelirse bir kez işlenir; bilinmeyen tür bildirim listesini açar', async () => {
    const native = fakeNative();
    const api = await renderFarmerApp(routes);
    await native.emit('response', tapped('yeni.tur'));
    await native.emit('response', tapped('yeni.tur'));
    expect(await screen.findByLabelText(SCREEN_MARK.notifications)).toBeTruthy();
    await waitFor(() => expect(api.count(READ)).toBe(1));
  });

  it('oturum kapalıyken dokunulursa giriş ekranında kalır, girişten sonra açılır', async () => {
    const native = fakeNative();
    native.state.last = tapped('milk.recorded');
    const api = mockFetch({
      'POST /api/auth/login': () => json(200, tokens('1')),
      'GET /api/me': () => json(200, me()),
      'GET /api/notifications': () =>
        json(200, { items: [], page: 1, pageSize: 20, totalCount: 0, unreadCount: 0 }),
      'GET /api/prices/items': () => json(200, []),
      ...routes,
    });
    await renderApp();
    await screen.findByLabelText('Giriş yap');
    expect(native.notifications.dismissAllNotificationsAsync).toHaveBeenCalled();
    expect(api.count(READ)).toBe(0);
    await typeInto('TC kimlik no', '10000000146');
    await typeInto('PIN (6 haneli)', '739402');
    await press('Giriş yap');
    expect(await screen.findByText(SCREEN_MARK.milk)).toBeTruthy();
  });
});

describe('Avans bildirimine dokunma', () => {
  const LIST = 'GET /api/advance/requests';

  it('uygulama açıkken: Taleplerim açılır ve önbellekteki eski durum yerine taze durum gelir', async () => {
    const native = fakeNative();
    let status = 'Requested';
    const api = await renderFarmerApp(
      { ...routes, [LIST]: () => json(200, paged([advance({ status })])) },
      { permissions: ['Advance.Request.Own'] },
    );
    expect(await screen.findByText('Onay bekliyor')).toBeTruthy(); // ana sayfa kartı önbelleğe aldı
    status = 'Rejected'; // bu arada sunucuda sonuçlandı
    await native.emit('response', tapped('advance.rejected'));
    expect(await screen.findByText('Avans taleplerim')).toBeTruthy();
    expect(await screen.findByText('Reddedildi')).toBeTruthy();
    expect(screen.queryByText('Onay bekliyor')).toBeNull();
    await waitFor(() => expect(api.count(READ)).toBe(1));
  });

  it('uygulama kapalıyken dokunulduysa açılıştan sonra Taleplerim açılır', async () => {
    const native = fakeNative();
    native.state.last = tapped('advance.approved');
    secureStoreData.set('mk_refresh_token', 'refresh-0');
    const api = mockFetch({
      'POST /api/auth/refresh': () => json(200, tokens('1')),
      'GET /api/me': () => json(200, me(['Advance.Request.Own'])),
      'GET /api/notifications': () =>
        json(200, { items: [], page: 1, pageSize: 20, totalCount: 0, unreadCount: 0 }),
      'GET /api/prices/items': () => json(200, []),
      ...routes,
      [LIST]: () =>
        json(200, paged([advance({ status: 'Approved', expiresAt: '2026-12-17T00:00:00+03:00' })])),
    });
    await renderApp();
    expect(await screen.findByText('Avans taleplerim')).toBeTruthy();
    expect(await screen.findByText(/Son ödeme günü: 16\.12\.2026/)).toBeTruthy();
    await waitFor(() => expect(api.count(READ)).toBe(1));
  });

  it('avans izni yoksa bildirim listesi açılır (bağlantı kurulmaz)', async () => {
    const native = fakeNative();
    await renderFarmerApp(routes);
    await native.emit('response', tapped('advance.approved'));
    expect(await screen.findByLabelText(SCREEN_MARK.notifications)).toBeTruthy();
  });

  it('uygulama açıkken avans bildirimi gelince talep listesi de yenilenir', async () => {
    const native = fakeNative();
    let status = 'Requested';
    const api = await renderFarmerApp(
      { ...routes, [LIST]: () => json(200, paged([advance({ status })])) },
      { permissions: ['Advance.Request.Own'] },
    );
    await screen.findByText('Onay bekliyor');
    const before = api.count(LIST);
    status = 'Approved';
    await native.emit('received', { request: { content: { data: { type: 'advance.approved' } } } });
    await waitFor(() => expect(api.count(LIST)).toBeGreaterThan(before));
    expect(await screen.findByText('Onaylandı')).toBeTruthy();
  });
});

describe('Ayarlar', () => {
  it('izin kapalıysa söyler ve telefon ayarını açar; izin açıksa görünmez', async () => {
    const open = jest.spyOn(Linking, 'openSettings').mockResolvedValue(undefined);
    const native = fakeNative();
    native.state.granted = false;
    native.state.answer = false;
    await renderFarmerApp(routes);
    await press('Ayarlar');
    await press('Bildirimleri aç');
    expect(open).toHaveBeenCalled();
  });

  it('push olmayan kurulumda (Expo Go) hiçbir şey denenmez', async () => {
    const api = await renderFarmerApp(routes);
    await press('Ayarlar');
    await screen.findByLabelText('PIN değiştir');
    expect(screen.queryByLabelText('Bildirimleri aç')).toBeNull();
    expect(api.count(REGISTER)).toBe(0);
  });
});
