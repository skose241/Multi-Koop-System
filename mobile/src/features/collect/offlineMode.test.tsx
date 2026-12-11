import NetInfo from '@react-native-community/netinfo';
import { act, fireEvent } from '@testing-library/react-native';
import { getOfflineStore } from '../../offline/store';
import { ALL_PERMS, freezeDate, me, renderFarmerApp } from '../../test/farmerApp';
import { json, mockFetch, problem, tokens } from '../../test/fetchMock';
import { renderApp } from '../../test/renderApp';
import { secureStoreData, secureStoreFailures } from '../../test/secureStoreMock';
import { batchCreated } from '../../test/collectFixtures';
import {
  collectorMe,
  emitNetInfo,
  openCollectList,
  renderCollectorApp,
  screen,
  seedOfflineCollector,
  tap,
  typeKg,
  waitFor,
} from '../../test/collectApp';
import { packageDto } from '../../test/collectFixtures';

type Routes = Parameters<typeof mockFetch>[0];

beforeEach(() => {
  freezeDate('2026-12-10T09:00:00Z');
  (NetInfo.addEventListener as jest.Mock).mockClear();
});
afterEach(() => jest.useRealTimers());

const BANNER = 'İnternet yok. Kayıtlar telefonda saklanıyor.';
const networkDown = () => new Error('ağ yok') as unknown as Response;

/** Açılışta ağ yok: refresh isteği ağ hatasıyla düşer. */
function offlineRoutes(extra: Routes = {}): Routes {
  return {
    'POST /api/auth/refresh': networkDown,
    ...extra,
  };
}

async function renderOffline(routes: Routes = offlineRoutes()) {
  secureStoreData.set('mk_refresh_token', 'refresh-0');
  const api = mockFetch(routes);
  await renderApp();
  return api;
}

describe('İnternetsiz açılış', () => {
  it('daha önce giriş yapmış toplayıcı: "Bağlantı yok" yerine toplama ekranı, şerit ve yalnızca toplama ekranları', async () => {
    await seedOfflineCollector();
    await renderOffline();
    expect(await screen.findByText(BANNER)).toBeTruthy();
    expect(await screen.findByText('Kalan hane: 3 / 3')).toBeTruthy();
    expect(screen.queryByText('Bağlantı yok')).toBeNull();
    expect(screen.queryByLabelText('Ayarlar')).toBeNull(); // diğer ekranlar açılmaz
    expect(screen.queryByText(/^Merhaba/)).toBeNull();
  });

  it('sunucu hatasında (5xx) da toplama moduna geçer', async () => {
    await seedOfflineCollector();
    await renderOffline({ 'POST /api/auth/refresh': () => problem(503, 'internal_error') });
    expect(await screen.findByText(BANNER)).toBeTruthy();
  });

  it('toplayıcı olmayan (profili yok) kullanıcıda eski "Bağlantı yok" davranışı sürer', async () => {
    await renderOffline();
    expect(await screen.findByText('Bağlantı yok')).toBeTruthy();
    expect(screen.queryByText(BANNER)).toBeNull();
    expect(screen.getByLabelText('Tekrar dene')).toBeTruthy();
  });

  it('güvenli depo hatasında internetsiz moda geçilmez', async () => {
    await seedOfflineCollector();
    secureStoreFailures.getItem = Infinity;
    await renderOffline();
    expect(await screen.findByText('Giriş yapılamadı')).toBeTruthy();
    expect(screen.queryByText(BANNER)).toBeNull();
  });

  it('refresh belirteci yoksa internetsiz moda geçilmez (giriş ekranı)', async () => {
    await seedOfflineCollector();
    mockFetch(offlineRoutes());
    await renderApp();
    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
  });

  it('oturum sunucuca bitirilmişse (401) giriş ekranı gelir; profil ve paket silinir, kuyruk KALIR', async () => {
    const repo = await seedOfflineCollector({ rows: [{}] });
    await renderOffline({ 'POST /api/auth/refresh': () => problem(401, 'unauthorized') });
    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    await waitFor(async () => expect(await repo.getProfile()).toBeNull());
    expect(await repo.getPackage('u1')).toBeNull();
    expect(await repo.listQueue('u1')).toHaveLength(1);
  });

  it('hiç paket indirilmemişse açıkça "İlk kullanımda internet gerekir" der', async () => {
    const repo = await getOfflineStore();
    await repo.saveProfile('u1', 'Test Çiftçi', '2026-12-10T08:00:00Z');
    await renderOffline();
    expect(
      await screen.findByText(
        'İlk kullanımda internet gerekir. İnternete bağlanınca hane listesi indirilir.',
      ),
    ).toBeTruthy();
  });

  it('internetsiz kayıt telefona yazılır; bağlantı dönünce yazılmakta olan değer kaybolmaz, sonra eşitlenir ve normal moda dönülür', async () => {
    await seedOfflineCollector();
    const routes = offlineRoutes({
      'GET /api/me': () => json(200, collectorMe()),
      'GET /api/milk/collector-package': () => json(200, packageDto()),
      'POST /api/milk/records/batch': (req) =>
        json(200, batchCreated((req.body as { items: never[] }).items)),
      'GET /api/notifications': () =>
        json(200, { items: [], page: 1, pageSize: 20, totalCount: 0, unreadCount: 0 }),
      'GET /api/prices/items': () => json(200, []),
    });
    const api = await renderOffline(routes);
    await screen.findByText(BANNER);

    // Önce bir kaydı tamamen internetsiz gir.
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    await typeKg('14,5');
    await tap('Kaydet');
    expect(await screen.findByText(/^Kaydedildi\. 1001 Ali Yılmaz: 14,5 kg/)).toBeTruthy();
    const repo = await getOfflineStore();
    expect(await repo.listQueue('u1')).toMatchObject([{ kg: '14.5', householdId: 'h1' }]);
    expect(api.count('POST /api/milk/records/batch')).toBe(0);

    // İkinci hanede değer yazılırken bağlantı geliyor.
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1002/));
    await typeKg('21,75');
    routes['POST /api/auth/refresh'] = () => json(200, tokens('1'));
    await emitNetInfo(true);
    expect(
      await screen.findByText(
        'Bağlantı geldi. Yazdığınız kayıt kaydedilince uygulama normal haline döner.',
      ),
    ).toBeTruthy();
    // Ekran sökülmedi: yazılan değer yerinde.
    expect(screen.getByTestId('kg-input').props.value).toBe('21,75');
    expect(screen.queryByText(/^Merhaba/)).toBeNull();

    await tap('Kaydet');
    // Kayıt bittikten sonra normal moda dönülür; telefondaki iki kayıt da gönderilir.
    expect(await screen.findByText('Merhaba, Test Çiftçi')).toBeTruthy();
    await waitFor(async () => expect(await repo.listQueue('u1')).toEqual([]));
    const sent = api
      .of('POST /api/milk/records/batch')
      .flatMap((r) => (r.body as { items: { householdId: string; kg: number }[] }).items);
    expect(sent.map((i) => [i.householdId, i.kg]).sort()).toEqual([
      ['h1', 14.5],
      ['h2', 21.75],
    ]);
    expect(screen.queryByText(BANNER)).toBeNull();
  });

  it('internetsiz modda çıkış: bekleyen kayıt sayısıyla uyarır; çıkışta kayıtlar kalır, hane listesi silinir', async () => {
    const repo = await seedOfflineCollector({ rows: [{}, { householdId: 'h2' }] });
    await renderOffline();
    await screen.findByText(BANNER);
    await tap('Bu telefondan çık');
    expect(await screen.findByText('Gönderilmemiş kayıt var')).toBeTruthy();
    expect(screen.getByText(/Telefonda gönderilmemiş 2 süt kaydı var/)).toBeTruthy();
    expect(screen.getByText(/yalnızca aynı kişi yeniden giriş yapınca gönderilir/)).toBeTruthy();
    await tap('Yine de çık');
    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    expect(await repo.listQueue('u1')).toHaveLength(2);
    expect(await repo.getPackage('u1')).toBeNull();
    expect(await repo.getProfile()).toBeNull();
    expect(secureStoreData.has('mk_refresh_token')).toBe(false);
  });

  it('"Bağlantı yok" ekranından çıkışta da gönderilmemiş kayıt sayısı uyarılır', async () => {
    const repo = await getOfflineStore();
    await repo.insertQueue({
      clientId: '11111111-1111-4111-8111-111111111111',
      userId: 'someone',
      householdId: 'h1',
      memberNo: '1001',
      displayName: 'Ali',
      collectionDate: '2026-12-10',
      session: 'Morning',
      kg: '5',
      source: 'Manual',
      deviceReadingId: null,
      measuredAt: '2026-12-10T05:00:00Z',
      createdAt: '2026-12-10T05:00:00Z',
    });
    await renderOffline();
    await tap('Bu telefondan çık');
    expect(await screen.findByText(/Telefonda gönderilmemiş 1 süt kaydı var/)).toBeTruthy();
    await tap('Yine de çık');
    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    expect(await repo.listQueue('someone')).toHaveLength(1);
  });
});

describe('Çıkış ve kullanıcı ayrımı', () => {
  it('Ayarlar çıkışında bekleyen kayıt sayıyla uyarılır; kayıtlar ve yalnızca onlar telefonda kalır', async () => {
    const api = await renderCollectorApp({
      'POST /api/auth/logout': () => new Response(null, { status: 204 }),
    });
    const repo = await getOfflineStore();
    await waitFor(async () => expect(await repo.getPackage('u1')).not.toBeNull());
    await repo.insertQueue({
      clientId: '22222222-2222-4222-8222-222222222222',
      userId: 'u1',
      householdId: 'h1',
      memberNo: '1001',
      displayName: 'Ali',
      collectionDate: '2026-12-10',
      session: 'Morning',
      kg: '5',
      source: 'Manual',
      deviceReadingId: null,
      measuredAt: '2026-12-10T05:00:00Z',
      createdAt: '2026-12-10T05:00:00Z',
    });
    await tap('Ayarlar');
    await tap('Çıkış yap');
    expect(await screen.findByText(/Telefonda gönderilmemiş 1 süt kaydı var/)).toBeTruthy();
    await tap('Yine de çık');
    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    expect(api.count('POST /api/auth/logout')).toBe(1);
    expect(await repo.listQueue('u1')).toHaveLength(1);
    expect(await repo.getPackage('u1')).toBeNull();
    expect(await repo.getProfile()).toBeNull();
  });

  it('bekleyen kayıt yoksa çıkış onayı eskisi gibi uyarısızdır', async () => {
    await renderCollectorApp({
      'POST /api/auth/logout': () => new Response(null, { status: 204 }),
    });
    await tap('Ayarlar');
    await tap('Çıkış yap');
    expect(await screen.findByText('Çıkış yapılsın mı?')).toBeTruthy();
    expect(screen.queryByText(/gönderilmemiş/)).toBeNull();
  });

  it('başka kullanıcı telefona girerse öncekinin kuyruğunu göremez', async () => {
    const repo = await seedOfflineCollector({ rows: [{}] });
    expect(await repo.listQueue('u1')).toHaveLength(1);
    // Telefona başkası (u2) giriyor.
    secureStoreData.set('mk_refresh_token', 'refresh-0');
    mockFetch({
      'POST /api/auth/refresh': () => json(200, tokens('1')),
      'GET /api/me': () => json(200, { ...collectorMe(), userId: 'u2', fullName: 'Başka Kişi' }),
      'GET /api/milk/collector-package': () => json(200, packageDto()),
      'GET /api/notifications': () =>
        json(200, { items: [], page: 1, pageSize: 20, totalCount: 0, unreadCount: 0 }),
      'GET /api/prices/items': () => json(200, []),
    });
    await renderApp();
    await screen.findByText('Merhaba, Başka Kişi');
    expect(await screen.findByText('Gönderilmeyi bekleyen: 0')).toBeTruthy();
    expect(await repo.listQueue('u2')).toEqual([]);
    expect(await repo.listQueue('u1')).toHaveLength(1);
    await waitFor(async () => expect((await repo.getProfile())?.userId).toBe('u2'));
  });

  it('izni olmayan kullanıcı: hane listesi/profil telefonda tutulmaz', async () => {
    const repo = await seedOfflineCollector();
    await renderFarmerApp({}, { permissions: ALL_PERMS });
    await waitFor(async () => expect(await repo.getProfile()).toBeNull());
    expect(await repo.getPackage('u1')).toBeNull();
    expect(me(ALL_PERMS).permissions).not.toContain('Milk.Record.Create');
  });
});

describe('Gönderilecekler ekranı', () => {
  async function openQueue(
    routes: Routes = {},
    rows: Parameters<typeof seedOfflineCollector>[0] = {},
  ) {
    const api = await renderCollectorApp(routes);
    const repo = await getOfflineStore();
    await waitFor(async () => expect(await repo.getPackage('u1')).not.toBeNull());
    return { api, repo, rows };
  }

  it('çakışma: iki değer görünür, "Anladım" kapatır; sistemdeki değer geçerli kalır', async () => {
    const repo = await seedOfflineCollector();
    const row = {
      clientId: '33333333-3333-4333-8333-333333333333',
      userId: 'u1',
      householdId: 'h2',
      memberNo: '1002',
      displayName: 'Işık Şahin',
      collectionDate: '2026-12-10',
      session: 'Morning' as const,
      kg: '8',
      source: 'Manual' as const,
      deviceReadingId: null,
      measuredAt: '2026-12-10T05:00:00Z',
      createdAt: '2026-12-10T05:00:00Z',
    };
    await repo.insertQueue(row);
    await repo.resolveConflict(
      'u1',
      row.clientId,
      { id: 'srv-1', kg: '30', recordedByMe: false },
      null,
      'm',
    );
    await renderCollectorApp();
    await openCollectList();
    await fireEvent.press(await screen.findByLabelText(/^Gönderim\./));
    expect(await screen.findByText('Sorunlu kayıtlar')).toBeTruthy();
    expect(screen.getByText('Sizin yazdığınız: 8 kg')).toBeTruthy();
    expect(screen.getByText('Sistemdeki: 30 kg')).toBeTruthy();
    expect(screen.getByText(/Değer farklıysa muhasebeye başvurun/)).toBeTruthy();
    await tap('Anladım');
    expect(
      await screen.findByText(/Bu miktar sisteme girilmedi\. Muhasebeye söylediniz mi\?/),
    ).toBeTruthy();
    await tap('Evet, söyledim');
    await waitFor(async () => expect(await repo.listQueue('u1')).toEqual([]));
    expect(await screen.findByText('Telefonda gönderilmemiş kayıt yok.')).toBeTruthy();
  });

  it('"Şimdi gönder": bağlantı yoksa kayıtlar durur ve nedeni söylenir; sonra gider ve son gönderim zamanı görünür', async () => {
    let online = false;
    const { repo, api } = await openQueue({
      'POST /api/milk/records/batch': (req) =>
        online ? json(200, batchCreated((req.body as { items: never[] }).items)) : networkDown(),
    });
    await openCollectList();
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    await typeKg('10');
    await tap('Kaydet');
    await screen.findByText(/^Kaydedildi\./);
    await fireEvent.press(await screen.findByLabelText(/^Gönderim\./));
    expect(await screen.findByText('Henüz gönderim yapılmadı.')).toBeTruthy();
    await tap('Şimdi gönder');
    expect(
      await screen.findByText(
        'İnternet yok. Kayıtlar telefonda duruyor, bağlantı gelince gönderilecek.',
      ),
    ).toBeTruthy();
    expect(await repo.listQueue('u1')).toHaveLength(1);
    expect(screen.getByText(/Gönderildi mi bilinmiyor/)).toBeTruthy();

    online = true;
    await tap('Şimdi gönder');
    expect(await screen.findByText('1 kayıt gönderildi.')).toBeTruthy();
    expect(await screen.findByText(/^Son başarılı gönderim: 10\.12\.2026/)).toBeTruthy();
    expect(await repo.listQueue('u1')).toEqual([]);
    // Aynı kayıt iki kez gönderilmedi (ilk deneme ağ hatası, ikincisi başarı; aynı clientId).
    const ids = api
      .of('POST /api/milk/records/batch')
      .map((r) => (r.body as { items: { clientId: string }[] }).items[0]!.clientId);
    expect(new Set(ids).size).toBe(1);
  });

  it('gönderilmemiş kayıt değiştirilebilir; gönderilmeye başlanmış kayıt değiştirilemez', async () => {
    const repo = await seedOfflineCollector({ rows: [{ kg: '10' }] });
    await renderOffline();
    await screen.findByText(BANNER);
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    await tap('Değeri değiştir');
    await typeKg('11,5');
    await tap('Değişikliği kaydet');
    await screen.findByText(/^Değiştirildi\./);
    expect((await repo.listQueue('u1'))[0]?.kg).toBe('11.5');

    // Gönderilmeye başlanmış (sonucu bilinmeyen) kayıt: değiştirme/silme yok, nedeni yazılı.
    const [row] = await repo.listQueue('u1');
    await repo.markSending('u1', [row!.clientId]);
    await emitNetInfo(true); // ekran verisini yeniler
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    expect(await screen.findByText(/gönderilmeye başlandı, sonucu henüz bilinmiyor/)).toBeTruthy();
    expect(screen.queryByLabelText('Değeri değiştir')).toBeNull();
    expect(screen.queryByLabelText('Kaydı sil')).toBeNull();
  });

  it('gönderilmemiş kayıt silinir (onayla)', async () => {
    const repo = await seedOfflineCollector({ rows: [{ householdId: 'h3', memberNo: '1003' }] });
    await renderOffline();
    await screen.findByText(BANNER);
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1003/));
    await tap('Kaydı sil');
    await tap('Evet, sil');
    expect(await screen.findByText('Kayıt silindi.')).toBeTruthy();
    expect(await repo.listQueue('u1')).toEqual([]);
  });
});

describe('Saat farkı ve gün', () => {
  it('telefon saati yanlışsa "bugün" sunucu saatine göre hesaplanır', async () => {
    // Telefon: 10 Aralık 23:30 (TR). Gerçek saat: 11 Aralık 00:10 (TR).
    jest.useRealTimers();
    freezeDate('2026-12-10T20:30:00Z');
    await renderCollectorApp(
      {},
      {
        packageBody: {
          serverTime: '2026-12-10T21:10:00+00:00',
          today: '2026-12-11',
        },
      },
    );
    await openCollectList();
    expect(await screen.findByText('Bugün (11.12.2026)')).toBeTruthy();
    expect(screen.getByText('Dün (10.12.2026)')).toBeTruthy();
    expect(screen.getByText('2 gün önce (09.12.2026)')).toBeTruthy();
    // Kayıt, düzeltilmiş güne yazılır.
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    await typeKg('5');
    await tap('Kaydet');
    // Telefon saati 40 dk farklı: kayıttan önce bugünün tarihi sorulur.
    expect(await screen.findByText('Bugün 11 Aralık 2026 Cuma mi?')).toBeTruthy();
    await tap('Evet');
    await screen.findByText(/^Kaydedildi\./);
    const row = (await (await getOfflineStore()).listQueue('u1'))[0]!;
    expect(row.collectionDate).toBe('2026-12-11');
    expect(row.measuredAt <= '2026-12-10T21:10:30.000Z').toBe(true);
    expect(row.measuredAt >= '2026-12-10T21:09:00.000Z').toBe(true);
  });

  it('sağım varsayılanı saate göre; geri günler en çok maxBackdateDays kadar', async () => {
    jest.useRealTimers();
    freezeDate('2026-12-10T16:00:00Z'); // TR 19:00 -> akşam
    await renderCollectorApp({}, { packageBody: { serverTime: '2026-12-10T16:00:00+00:00' } });
    await openCollectList();
    expect(await screen.findByText('Akşam sağımı')).toBeTruthy();
    expect(screen.getByLabelText('Akşam, seçili')).toBeTruthy();
    expect(screen.queryByText(/3 gün önce/)).toBeNull();
  });

  it('Türkiye gece yarısı geçince uygulama açıkken gün güncellenir', async () => {
    jest.useRealTimers();
    jest.useFakeTimers({ now: new Date('2026-12-10T20:59:40Z') });
    await renderCollectorApp({}, { packageBody: { serverTime: '2026-12-10T20:59:40+00:00' } });
    await openCollectList();
    expect(await screen.findByText('Bugün (10.12.2026)')).toBeTruthy();
    await act(async () => {
      jest.setSystemTime(new Date('2026-12-10T21:00:05Z'));
      jest.advanceTimersByTime(30_000);
    });
    expect(await screen.findByText('Bugün (11.12.2026)')).toBeTruthy();
  });
});
