import { screen, act } from '@testing-library/react-native';
import { BackHandler } from 'react-native';
import { secureStoreData, secureStoreFailures } from '../../test/secureStoreMock';
import { json, mockFetch, problem, tokens } from '../../test/fetchMock';
import { press, renderApp, typeInto } from '../../test/renderApp';
import { accessTokenStore } from '../../api/session';
import { apiFetch } from '../../api/client';

const REFRESH_KEY = 'mk_refresh_token';
const DEVICE_KEY = 'mk_device_token';
// Sahte, geçerli biçimli değerler (gerçek kişi verisi değildir).
const TC = '10000000146';
const PIN = '482913';

const meOk = () =>
  json(200, { userId: 'u1', fullName: 'Test Çiftçi', householdId: 'h1', permissions: [] });

async function login() {
  await typeInto('TC kimlik no', TC);
  await typeInto('PIN (6 haneli)', PIN);
  await press('Giriş yap');
}

describe('Giriş', () => {
  it('doğru bilgilerle girer: cihaz belirteci gönderilir, belirteçler saklanır, ad görünür', async () => {
    secureStoreData.set(DEVICE_KEY, 'device-old');
    const api = mockFetch({
      'POST /api/auth/refresh': () => problem(401, 'unauthorized'),
      'POST /api/auth/login': () => json(200, tokens('1', { deviceToken: 'device-new' })),
      'GET /api/me': meOk,
    });
    await renderApp();
    await login();

    expect(await screen.findByText('Merhaba, Test Çiftçi')).toBeTruthy();
    const req = api.of('POST /api/auth/login')[0]!;
    expect(req.body).toEqual({ nationalId: TC, pin: PIN, deviceToken: 'device-old' });
    expect(req.headers.has('X-Auth-Mode')).toBe(false);
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1');
    expect(secureStoreData.get(DEVICE_KEY)).toBe('device-new');
    expect(accessTokenStore.get()).toBe('access-1');
    expect(api.of('GET /api/me')[0]!.headers.get('Authorization')).toBe('Bearer access-1');
  });

  it('hatalı PIN: mesaj gösterilir, PIN alanı temizlenir, "PIN\'imi unuttum" yolu durur', async () => {
    mockFetch({ 'POST /api/auth/login': () => problem(401, 'unauthorized') });
    await renderApp();
    await login();

    expect(await screen.findByText(/TC kimlik no veya PIN hatalı/)).toBeTruthy();
    expect((await screen.findByLabelText('PIN (6 haneli)')).props.value).toBe('');
    expect(screen.getByLabelText("İlk giriş / PIN'imi unuttum")).toBeTruthy();
    expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
  });

  it('ağ hatasında "Bağlantı yok" mesajı gösterir', async () => {
    mockFetch({ 'POST /api/auth/login': () => new Error('network') });
    await renderApp();
    await login();
    expect(await screen.findByText(/Bağlantı yok/)).toBeTruthy();
  });

  it('geçersiz alanlarda sunucuya istek gitmez', async () => {
    const api = mockFetch({});
    await renderApp();
    await typeInto('TC kimlik no', '123');
    await typeInto('PIN (6 haneli)', '12');
    await press('Giriş yap');

    expect(await screen.findByText('TC kimlik no 11 haneli olmalıdır.')).toBeTruthy();
    expect(screen.getByText('PIN 6 haneli ve yalnızca rakamlardan oluşmalıdır.')).toBeTruthy();
    expect(api.count('POST /api/auth/login')).toBe(0);
  });

  it('rakam dışı karakterler alana girilmez', async () => {
    mockFetch({});
    await renderApp();
    await typeInto('TC kimlik no', '1a2 3b');
    expect((await screen.findByLabelText('TC kimlik no')).props.value).toBe('123');
  });

  it('çift dokunuş tek istek gönderir', async () => {
    let release: (r: Response) => void = () => undefined;
    const api = mockFetch({
      'POST /api/auth/login': () => new Promise<Response>((r) => (release = r)),
      'GET /api/me': meOk,
    });
    await renderApp();
    await typeInto('TC kimlik no', TC);
    await typeInto('PIN (6 haneli)', PIN);
    await press('Giriş yap');
    await press('Giriş yap');
    await act(async () => release(json(200, tokens('1'))));

    expect(await screen.findByText('Merhaba, Test Çiftçi')).toBeTruthy();
    expect(api.count('POST /api/auth/login')).toBe(1);
  });
});

describe('Uygulama açılışı', () => {
  it('saklı oturum geçerliyse doğrudan ana sayfa açılır ve dönen belirteç saklanır', async () => {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    mockFetch({
      'POST /api/auth/refresh': () => json(200, tokens('1')),
      'GET /api/me': meOk,
    });
    await renderApp();
    expect(await screen.findByText('Merhaba, Test Çiftçi')).toBeTruthy();
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1');
  });

  it('ağ yoksa "Bağlantı yok" gösterir, belirteçleri silmez; tekrar denenince girer', async () => {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    let online = false;
    mockFetch({
      'POST /api/auth/refresh': () => (online ? json(200, tokens('1')) : new Error('network')),
      'GET /api/me': meOk,
    });
    await renderApp();
    expect(await screen.findByText('Bağlantı yok')).toBeTruthy();
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-0');

    online = true;
    await press('Tekrar dene');
    expect(await screen.findByText('Merhaba, Test Çiftçi')).toBeTruthy();
  });

  it('sunucu refresh belirtecini reddederse (401) giriş ekranına döner ve belirteci siler', async () => {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    mockFetch({ 'POST /api/auth/refresh': () => problem(401, 'unauthorized') });
    await renderApp();
    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
  });
});

describe("İlk giriş / PIN'imi unuttum (OTP)", () => {
  beforeEach(() =>
    jest.useFakeTimers({ doNotFake: ['nextTick', 'queueMicrotask', 'setImmediate'] }),
  );
  afterEach(() => jest.useRealTimers());

  it('kod ister, 60 sn bekleme uygular, kod + yeni PIN ile giriş yapar', async () => {
    const api = mockFetch({
      'POST /api/auth/refresh': () => problem(401, 'unauthorized'),
      'POST /api/auth/otp/request': () => json(200, { message: 'x', validMinutes: 5 }),
      'POST /api/auth/otp/verify': () => json(200, tokens('1', { deviceToken: 'device-1' })),
      'GET /api/me': meOk,
    });
    await renderApp();
    await press("İlk giriş / PIN'imi unuttum");
    await typeInto('TC kimlik no', TC);
    await typeInto('Telefon (05xx xxx xx xx)', '0555 000 00 00');
    await press('Kod gönder');

    // Yanıt kişinin kayıtlı olduğunu söylemez.
    expect(
      await screen.findByText(
        /Bilgileriniz kayıtlıysa telefonunuza SMS gönderildi \(kod 5 dakika geçerlidir\)/,
      ),
    ).toBeTruthy();
    expect(api.of('POST /api/auth/otp/request')[0]!.body).toEqual({
      nationalId: TC,
      phone: '0555 000 00 00',
    });

    const resend = await screen.findByLabelText('Yeni kod için 60 sn bekleyin');
    expect(resend.props.accessibilityState?.disabled).toBe(true);
    for (let i = 0; i < 60; i++) {
      await act(async () => {
        await jest.advanceTimersByTimeAsync(1000);
      });
    }
    const ready = await screen.findByLabelText('Kodu tekrar iste');
    expect(ready.props.accessibilityState?.disabled).toBeFalsy();

    await typeInto('SMS kodu (6 haneli)', '123456');
    await typeInto('Yeni PIN (6 haneli)', PIN);
    await typeInto('Yeni PIN (tekrar)', PIN);
    await press("PIN'i kaydet ve giriş yap");

    expect(await screen.findByText('Merhaba, Test Çiftçi')).toBeTruthy();
    expect(api.of('POST /api/auth/otp/verify')[0]!.body).toEqual({
      nationalId: TC,
      code: '123456',
      newPin: PIN,
    });
    expect(secureStoreData.get(DEVICE_KEY)).toBe('device-1');
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1');
  });

  it('PIN tekrarı uyuşmazsa istek gönderilmez; hatalı kodda mesaj gösterilir', async () => {
    const api = mockFetch({
      'POST /api/auth/refresh': () => problem(401, 'unauthorized'),
      'POST /api/auth/otp/request': () => json(200, { message: 'x', validMinutes: 5 }),
      'POST /api/auth/otp/verify': () => problem(400, 'invalid_otp'),
    });
    await renderApp();
    await press("İlk giriş / PIN'imi unuttum");
    await typeInto('TC kimlik no', TC);
    await typeInto('Telefon (05xx xxx xx xx)', '05550000000');
    await press('Kod gönder');

    await typeInto('SMS kodu (6 haneli)', '123456');
    await typeInto('Yeni PIN (6 haneli)', PIN);
    await typeInto('Yeni PIN (tekrar)', '000111');
    await press("PIN'i kaydet ve giriş yap");
    expect(await screen.findByText("PIN'ler eşleşmiyor.")).toBeTruthy();
    expect(api.count('POST /api/auth/otp/verify')).toBe(0);

    await typeInto('Yeni PIN (tekrar)', PIN);
    await press("PIN'i kaydet ve giriş yap");
    expect(await screen.findByText(/Doğrulama kodu hatalı veya süresi dolmuş/)).toBeTruthy();
  });
});

describe('Ayarlar: çıkış ve PIN değiştirme', () => {
  async function openSettings() {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    secureStoreData.set(DEVICE_KEY, 'device-1');
    await renderApp();
    await screen.findByText('Merhaba, Test Çiftçi');
    await press('Ayarlar');
  }

  it('çıkışta sunucuya logout gider; belirteçler, cihaz belirteci ve önbellek silinir', async () => {
    const api = mockFetch({
      'POST /api/auth/refresh': () => json(200, tokens('1')),
      'GET /api/me': meOk,
      'POST /api/auth/logout': () => new Response(null, { status: 204 }),
    });
    await openSettings();
    await press('Çıkış yap');
    await press('Evet, çıkış yap');

    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    expect(api.of('POST /api/auth/logout')[0]!.body).toEqual({ refreshToken: 'refresh-1' });
    expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
    expect(secureStoreData.has(DEVICE_KEY)).toBe(false);
    expect(accessTokenStore.get()).toBeNull();
  });

  it('sunucuya ulaşılamazsa oturum korunur; "yine de çık" yalnızca yerel temizler', async () => {
    mockFetch({
      'POST /api/auth/refresh': () => json(200, tokens('1')),
      'GET /api/me': meOk,
      'POST /api/auth/logout': () => new Error('network'),
    });
    await openSettings();
    await press('Çıkış yap');
    await press('Evet, çıkış yap');

    expect(await screen.findByText(/Çıkış yapılamadı/)).toBeTruthy();
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1');

    await press('Yine de bu telefondan çık');
    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
  });

  it('PIN değiştirince dönen yeni belirteçler (ve cihaz belirteci) saklanır', async () => {
    const api = mockFetch({
      'POST /api/auth/refresh': () => json(200, tokens('1')),
      'GET /api/me': meOk,
      'POST /api/auth/change-pin': () => json(200, tokens('2', { deviceToken: 'device-2' })),
    });
    await openSettings();
    await press('PIN değiştir');
    await typeInto('Şimdiki PIN', PIN);
    await typeInto('Yeni PIN (6 haneli)', '739105');
    await typeInto('Yeni PIN (tekrar)', '739105');
    await press("PIN'i değiştir");

    expect(await screen.findByText("PIN'iniz değiştirildi.")).toBeTruthy();
    expect(api.of('POST /api/auth/change-pin')[0]!.body).toEqual({
      currentPin: PIN,
      newPin: '739105',
      deviceToken: 'device-1',
    });
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-2');
    expect(secureStoreData.get(DEVICE_KEY)).toBe('device-2');
  });
});

describe('"Bağlantı yok" ekranı', () => {
  it('ağ hatasında internet uyarısı verir; sunucu hatasında vermez', async () => {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    mockFetch({ 'POST /api/auth/refresh': () => new Error('network') });
    await renderApp();
    expect(await screen.findByText(/nternet bağlantınızı kontrol/)).toBeTruthy();
  });

  it('sunucu hatasında "internetinizi kontrol edin" denmez', async () => {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    mockFetch({ 'POST /api/auth/refresh': () => problem(500, 'server_error') });
    await renderApp();
    expect(await screen.findByText(/Sunucuda geçici bir sorun var/)).toBeTruthy();
    expect(screen.queryByText(/nternet/)).toBeNull();
  });

  it('depo okunamazsa depo mesajı gösterilir ve belirteç silinmez', async () => {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    secureStoreFailures.getItem = Infinity;
    mockFetch({});
    await renderApp();
    expect(await screen.findByText(/güvenli deposu okunamadı/)).toBeTruthy();
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-0');
  });

  it('"Bu telefondan çık" onay sonrası yerel oturumu siler ve girişe döner', async () => {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    secureStoreData.set(DEVICE_KEY, 'device-1');
    const api = mockFetch({ 'POST /api/auth/refresh': () => new Error('network') });
    await renderApp();
    await press('Bu telefondan çık');
    expect(await screen.findByText('Bu telefondan çıkılsın mı?')).toBeTruthy();
    await press('Evet, çık');

    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    expect(secureStoreData.has(REFRESH_KEY)).toBe(false);
    expect(secureStoreData.has(DEVICE_KEY)).toBe(false);
    expect(api.count('POST /api/auth/logout')).toBe(0);
  });
});

describe('OTP: geri tuşu ve adımlar', () => {
  // RN 0.88'de BackHandler sahtesi yok: kayıtlı donanım geri tuşu işleyicilerini yakalayıp sondan başa çağırırız.
  const handlers: (() => boolean | null | undefined)[] = [];
  const pressBack = () => {
    for (let i = handlers.length - 1; i >= 0; i--) if (handlers[i]!()) return;
  };
  let spy: jest.SpyInstance;
  beforeEach(() => {
    handlers.length = 0;
    spy = jest.spyOn(BackHandler, 'addEventListener').mockImplementation(((
      _event: string,
      handler: () => boolean | null | undefined,
    ) => {
      handlers.push(handler);
      return { remove: () => void handlers.splice(handlers.indexOf(handler), 1) };
    }) as never);
  });
  afterEach(() => spy.mockRestore());

  async function toVerifyStep() {
    const api = mockFetch({
      'POST /api/auth/refresh': () => problem(401, 'unauthorized'),
      'POST /api/auth/otp/request': () => json(200, { message: 'x', validMinutes: 5 }),
    });
    await renderApp();
    await press("İlk giriş / PIN'imi unuttum");
    await typeInto('TC kimlik no', TC);
    await typeInto('Telefon (05xx xxx xx xx)', '05550000000');
    await press('Kod gönder');
    await screen.findByLabelText('SMS kodu (6 haneli)');
    return api;
  }

  it('Android geri tuşu önce birinci adıma döner; TC/telefon ve sayaç korunur; "Kodum var" yeniden SMS istemez', async () => {
    const api = await toVerifyStep();
    await act(async () => {
      pressBack();
    });

    // Hâlâ OTP ekranındayız (giriş ekranına çıkılmadı), birinci adımda.
    expect(await screen.findByLabelText('Telefon (05xx xxx xx xx)')).toBeTruthy();
    expect((await screen.findByLabelText('TC kimlik no')).props.value).toBe(TC);
    expect(screen.getByLabelText('Telefon (05xx xxx xx xx)').props.value).toBe('05550000000');
    // Aynı kişi için sayaç sürer: yeni istek engellenir.
    const send = screen.getByLabelText(/Yeni kod için \d+ sn bekleyin/);
    expect(send.props.accessibilityState?.disabled).toBe(true);

    await press('Kodum var');
    expect(await screen.findByLabelText('SMS kodu (6 haneli)')).toBeTruthy();
    expect(api.count('POST /api/auth/otp/request')).toBe(1);
  });

  it('TC/telefon değişince eski istek kullanılmaz: yeni kod istenebilir, "Kodum var" kalkar', async () => {
    const api = await toVerifyStep();
    await press('Bilgileri değiştir');
    await typeInto('TC kimlik no', '10000000147');
    expect(await screen.findByLabelText('Kod gönder')).toBeTruthy();
    expect(screen.queryByLabelText('Kodum var')).toBeNull();

    await press('Kod gönder');
    await screen.findByLabelText('SMS kodu (6 haneli)');
    expect(api.of('POST /api/auth/otp/request')[1]!.body).toMatchObject({
      nationalId: '10000000147',
    });
  });
});

describe('PIN değiştirme: yarış durumu', () => {
  it('değişim sürerken başlayan istek bekler, yeni belirteçle gider; 401 oturumu bitirmez, refresh çağrılmaz', async () => {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    let sideRequest: Promise<unknown> | undefined;
    const api = mockFetch({
      'POST /api/auth/refresh': () => json(200, tokens('1')),
      'GET /api/me': (req) => {
        const auth = req.headers.get('Authorization');
        return auth === 'Bearer access-1' || auth === 'Bearer access-2'
          ? meOk()
          : problem(401, 'unauthorized');
      },
      'GET /api/prices/items': () => json(200, []),
      'GET /api/notifications': () =>
        json(200, { items: [], page: 1, pageSize: 20, totalCount: 0, unreadCount: 0 }),
      'POST /api/auth/change-pin': () => {
        // PIN değişimi sürerken başka bir ekran istek atmaya çalışır.
        sideRequest = apiFetch('/api/prices/items');
        return json(200, tokens('2'));
      },
    });
    await renderApp();
    await screen.findByText('Merhaba, Test Çiftçi');
    await press('Ayarlar');
    await press('PIN değiştir');
    await typeInto('Şimdiki PIN', PIN);
    await typeInto('Yeni PIN (6 haneli)', '739105');
    await typeInto('Yeni PIN (tekrar)', '739105');
    await press("PIN'i değiştir");

    expect(await screen.findByText("PIN'iniz değiştirildi.")).toBeTruthy();
    await expect(sideRequest).resolves.toMatchObject({ status: 200 });
    expect(api.of('GET /api/prices/items').at(-1)!.headers.get('Authorization')).toBe(
      'Bearer access-2',
    );
    expect(api.count('POST /api/auth/refresh')).toBe(1); // yalnızca açılış
    expect(screen.queryByLabelText('Giriş yap')).toBeNull();
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-2');
  });
});

describe('PIN değiştirme: belirsiz sonuçlar', () => {
  async function openChangePin(routes: Parameters<typeof mockFetch>[0]) {
    secureStoreData.set(REFRESH_KEY, 'refresh-0');
    mockFetch({
      'POST /api/auth/refresh': () => json(200, tokens('1')),
      'GET /api/me': meOk,
      ...routes,
    });
    await renderApp();
    await screen.findByText('Merhaba, Test Çiftçi');
    await press('Ayarlar');
    await press('PIN değiştir');
    await typeInto('Şimdiki PIN', PIN);
    await typeInto('Yeni PIN (6 haneli)', '739105');
    await typeInto('Yeni PIN (tekrar)', '739105');
  }

  it('PIN değişti ama belirteçler saklanamadıysa yerel oturum biter ve açık mesaj gösterilir', async () => {
    await openChangePin({ 'POST /api/auth/change-pin': () => json(200, tokens('2')) });
    secureStoreFailures.setItem = 2;
    await press("PIN'i değiştir");

    expect(
      await screen.findByText("PIN'iniz değişti. Yeni PIN ile tekrar giriş yapın."),
    ).toBeTruthy();
    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    expect(accessTokenStore.get()).toBeNull();
  });

  it('yanıt ağda kaybolursa sonucun belirsiz olduğu söylenir, oturum silinmez', async () => {
    await openChangePin({ 'POST /api/auth/change-pin': () => new Error('network') });
    await press("PIN'i değiştir");

    expect(await screen.findByText(/PIN'iniz değişmiş olabilir/)).toBeTruthy();
    expect(secureStoreData.get(REFRESH_KEY)).toBe('refresh-1');
  });
});
