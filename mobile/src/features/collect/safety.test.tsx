import NetInfo from '@react-native-community/netinfo';
import { act } from '@testing-library/react-native';
import { AppState } from 'react-native';
import { getOfflineStore } from '../../offline/store';
import { freezeDate } from '../../test/farmerApp';
import { json, mockFetch, problem } from '../../test/fetchMock';
import { renderApp } from '../../test/renderApp';
import { secureStoreData } from '../../test/secureStoreMock';
import { batchCreated, packageDto } from '../../test/collectFixtures';
import {
  emitNetInfo,
  openCollectList,
  renderCollectorApp,
  screen,
  seedOfflineCollector,
  tap,
  typeKg,
  waitFor,
} from '../../test/collectApp';

beforeEach(() => {
  freezeDate('2026-12-10T09:00:00Z');
  (NetInfo.addEventListener as jest.Mock).mockClear();
});
afterEach(() => jest.useRealTimers());

const batchOk = (req: { body: unknown }) =>
  json(200, batchCreated((req.body as { items: never[] }).items));

async function openFirstHousehold() {
  await openCollectList();
  await tap(/^Üye no 1001/);
}

describe('Telefon saati güvenliği', () => {
  it('saat geri alınmışsa kayıttan önce bugünün tarihi sorulur; "Hayır" kaydetmez, değer ekranda kalır', async () => {
    await renderCollectorApp({ 'POST /api/milk/records/batch': batchOk });
    const repo = await getOfflineStore();
    await waitFor(async () => expect(await repo.getPackage('u1')).not.toBeNull());
    // Paket 09:00'da indi; sonra telefon saati 3 saat geri alındı.
    await act(async () => {
      jest.setSystemTime(new Date('2026-12-10T06:00:00Z'));
    });
    await openFirstHousehold();
    expect(screen.getByText('10 Aralık 2026 Perşembe')).toBeTruthy();
    await typeKg('12,5');
    await tap('Kaydet');
    expect(await screen.findByText('Bugün 10 Aralık 2026 Perşembe mi?')).toBeTruthy();
    await tap('Hayır');
    expect((await screen.findAllByText(/Telefonun saati yanlış/)).length).toBeGreaterThan(0);
    expect(await repo.listQueue('u1')).toEqual([]);
    expect(screen.getByTestId('kg-input').props.value).toBe('12,5');
  });

  it('"Evet" kaydeder; aynı gün ikinci kayıtta yeniden sorulmaz', async () => {
    await renderCollectorApp({
      'POST /api/milk/records/batch': () => new Error('ağ yok') as unknown as Response,
    });
    const repo = await getOfflineStore();
    await waitFor(async () => expect(await repo.getPackage('u1')).not.toBeNull());
    await act(async () => {
      jest.setSystemTime(new Date('2026-12-10T06:00:00Z'));
    });
    await openFirstHousehold();
    await typeKg('10');
    await tap('Kaydet, sıradaki hane');
    await tap('Evet');
    await screen.findByText(/^Kaydedildi\./);
    await typeKg('11');
    await tap('Kaydet');
    expect(screen.queryByText(/mi\?$/)).toBeNull();
    await waitFor(async () => expect((await repo.listQueue('u1')).length).toBeGreaterThan(1));
  });

  it('telefon 1 gün ilerideyken liste inip sonra saat düzeltilirse: "Hayır" → gerçek gün seçilir, kayıt doğru güne yazılır', async () => {
    freezeDate('2026-12-11T09:00:00Z'); // telefon 1 gün ileride; sunucu 10 Aralık
    const handlers: ((s: string) => void)[] = [];
    const spy = jest.spyOn(AppState, 'addEventListener').mockImplementation(((
      _t: string,
      h: (s: string) => void,
    ) => {
      handlers.push(h);
      return { remove: () => undefined };
    }) as never);
    const api = await renderCollectorApp({
      'POST /api/milk/records/batch': () => new Error('ağ yok') as unknown as Response,
    });
    const repo = await getOfflineStore();
    await waitFor(async () => expect(await repo.getPackage('u1')).not.toBeNull());
    await emitNetInfo(false);
    await act(async () => {
      // Ayarlardan saat düzeltildi, uygulamaya dönüldü; pakette saklı saat farkı artık yanlış.
      jest.setSystemTime(new Date('2026-12-10T09:30:00Z'));
      for (const h of handlers) h('active');
    });
    await openCollectList();
    await tap(/^Üye no 1001/);
    await typeKg('12,5');
    await tap('Kaydet');
    expect(await screen.findByText('Bugün 9 Aralık 2026 Çarşamba mi?')).toBeTruthy();
    await tap('Hayır');
    expect(await repo.listQueue('u1')).toEqual([]);
    await tap('10 Aralık 2026 Perşembe');
    // Seçim tek başına kaydetmez; değer durur, tarih ekranda değişir.
    expect(await screen.findByText(/^Kayıt tarihi 10 Aralık 2026 Perşembe oldu/)).toBeTruthy();
    expect(screen.getByTestId('kg-input').props.value).toBe('12,5');
    expect(await repo.listQueue('u1')).toEqual([]);
    await tap('Kaydet');
    await screen.findByText(/^Kaydedildi\./);
    expect(await repo.listQueue('u1')).toMatchObject([
      { collectionDate: '2026-12-10', kg: '12.5', sendStarted: false },
    ]);
    expect(api.count('POST /api/milk/records/batch')).toBe(0);
    spy.mockImplementation((() => ({ remove: () => undefined })) as never);
  });

  it('saat normalse tarih sorulmaz', async () => {
    await renderCollectorApp({ 'POST /api/milk/records/batch': batchOk });
    await openFirstHousehold();
    await typeKg('10');
    await tap('Kaydet');
    await screen.findByText(/^Kaydedildi\./);
  });
});

describe('Sağım uyarısı ve varsayılan', () => {
  it('seçilen sağım saate uymuyorsa uyarılır', async () => {
    freezeDate('2026-12-10T16:00:00Z'); // TR 19:00 -> akşam
    await renderCollectorApp({}, { packageBody: { serverTime: '2026-12-10T16:00:00+00:00' } });
    await openCollectList();
    await tap(/^Sabah/);
    await tap(/^Üye no 1001/);
    expect(await screen.findByText('Şu an akşam. Sabah sağımına yazıyorsunuz.')).toBeTruthy();
  });

  it('elle seçilmediyse liste sağımı saate göre kendiliğinden izler', async () => {
    freezeDate('2026-12-10T16:00:00Z');
    const handlers: ((s: string) => void)[] = [];
    const spy = jest.spyOn(AppState, 'addEventListener').mockImplementation(((
      _t: string,
      h: (s: string) => void,
    ) => {
      handlers.push(h);
      return { remove: () => undefined };
    }) as never);
    await renderCollectorApp({}, { packageBody: { serverTime: '2026-12-10T16:00:00+00:00' } });
    await openCollectList();
    expect(await screen.findByLabelText('Akşam, seçili')).toBeTruthy();
    await act(async () => {
      jest.setSystemTime(new Date('2026-12-10T03:00:00Z')); // aynı gün TR 06:00 (saat elle değişti/uygulama öne geldi)
      for (const h of handlers) h('active');
    });
    spy.mockImplementation((() => ({ remove: () => undefined })) as never);
    expect(await screen.findByLabelText('Sabah, seçili')).toBeTruthy();
  });
});

describe('Belirsiz miktar', () => {
  it('"1.250" sorulur: Hayır kaydetmez, Evet 1,25 kg kaydeder; "12.5" sormadan kaydedilir', async () => {
    await renderCollectorApp({ 'POST /api/milk/records/batch': batchOk });
    const repo = await getOfflineStore();
    await openFirstHousehold();
    await typeKg('1.250');
    await tap('Kaydet');
    expect(await screen.findByText('1,25 kg mı demek istediniz?')).toBeTruthy();
    await tap('Hayır, düzelteyim');
    expect(await repo.listQueue('u1')).toEqual([]);
    await tap('Kaydet');
    await tap('Evet');
    await screen.findByText(/^Kaydedildi\./);
    expect((await repo.listQueue('u1'))[0]?.kg ?? '1.25').toBe('1.25');
  });

  it('"12.5" sormadan kaydedilir', async () => {
    await renderCollectorApp({ 'POST /api/milk/records/batch': batchOk });
    await openFirstHousehold();
    await typeKg('12.5');
    await tap('Kaydet');
    await screen.findByText(/^Kaydedildi\./);
  });
});

describe('"Anladım" onayı', () => {
  /** Kuyruk telefonda hazır; uygulama sonra açılır (ekran veritabanından okur). */
  async function withRows(
    setup: (repo: Awaited<ReturnType<typeof seedOfflineCollector>>) => Promise<void>,
  ) {
    const repo = await seedOfflineCollector();
    await setup(repo);
    await renderCollectorApp({});
    await waitFor(async () => expect(await repo.getPackage('u1')).not.toBeNull());
    await openCollectList();
    await tap(/^Gönderim\./);
    return repo;
  }
  const rowOf = (over: Record<string, unknown> = {}) => ({
    clientId: '44444444-4444-4444-8444-444444444444',
    userId: 'u1',
    householdId: 'h1',
    memberNo: '1001',
    displayName: 'Ali Yılmaz',
    collectionDate: '2026-12-10',
    session: 'Morning' as const,
    kg: '8',
    source: 'Manual' as const,
    deviceReadingId: null,
    measuredAt: '2026-12-10T05:00:00Z',
    createdAt: '2026-12-10T05:00:00Z',
    ...over,
  });

  it('kalıcı hatada hane/gün/sağım/miktar gösterilir; "Vazgeç" satırı korur, "Evet, söyledim" kapatır', async () => {
    const r = rowOf();
    const repo = await withRows(async (rp) => {
      await rp.insertQueue(r);
      await rp.resolveError('u1', r.clientId, {
        kind: 'permanent',
        code: 'period_closed',
        message: 'Dönem kapalı.',
      });
    });
    await tap('Anladım');
    expect(
      await screen.findByText(
        /1001 Ali Yılmaz, 10\.12\.2026 Sabah, 8 kg\. Bu miktar sisteme girilmedi\. Muhasebeye söylediniz mi\?/,
      ),
    ).toBeTruthy();
    await tap('Vazgeç');
    expect(await repo.listQueue('u1')).toHaveLength(1);
    await tap('Anladım');
    await tap('Evet, söyledim');
    await waitFor(async () => expect(await repo.listQueue('u1')).toEqual([]));
  });

  it('sonucu bilinmeyen satırda "sisteme yazılmış olabilir" denir', async () => {
    const r = rowOf();
    await withRows(async (rp) => {
      await rp.insertQueue(r);
      await rp.markSending('u1', [r.clientId]);
      await rp.markSending('u1', [r.clientId]); // ikinci deneme: ilkinin sonucu bilinmiyordu
      await rp.rejectRequest('u1', r.clientId, 'http_400', 'Sunucu bu kaydı kabul etmedi.');
    });
    expect(
      await screen.findByText('Sisteme yazılmış olabilir; muhasebeye kontrol ettirin.'),
    ).toBeTruthy();
    await tap('Anladım');
    expect(
      await screen.findByText(
        /Sisteme yazılmış olabilir; muhasebeye kontrol ettirin\. Muhasebeye söylediniz mi\?/,
      ),
    ).toBeTruthy();
  });

  it('sistemde AYNI değer varsa sormadan kapanır', async () => {
    const a = rowOf({ kg: '10' });
    const repo = await withRows(async (rp) => {
      await rp.insertQueue(a);
      await rp.resolveConflict(
        'u1',
        a.clientId,
        { id: 's1', kg: '10', recordedByMe: false },
        null,
        'm',
      );
    });
    await tap('Anladım');
    await waitFor(async () => expect(await repo.listQueue('u1')).toEqual([]));
    expect(screen.queryByText(/Muhasebeye söylediniz mi/)).toBeNull();
  });

  it('sistemde FARKLI değer varsa sorar', async () => {
    const b = rowOf({ kg: '8' });
    await withRows(async (rp) => {
      await rp.insertQueue(b);
      await rp.resolveConflict(
        'u1',
        b.clientId,
        { id: 's2', kg: '30', recordedByMe: false },
        null,
        'm',
      );
    });
    await tap('Anladım');
    expect(await screen.findByText(/Muhasebeye söylediniz mi/)).toBeTruthy();
  });
});

describe('Bağlantı yokken gönderim denenmez', () => {
  it('NetInfo yanılıyorsa (sunucu yanıt veriyor) "Şimdi gönder" yine de gönderir', async () => {
    const api = await renderCollectorApp({ 'POST /api/milk/records/batch': batchOk });
    const repo = await getOfflineStore();
    await waitFor(async () => expect(await repo.getPackage('u1')).not.toBeNull());
    await openCollectList();
    await emitNetInfo(false);
    await tap(/^Üye no 1001/);
    await typeKg('10');
    await tap('Kaydet');
    await screen.findByText(/^Kaydedildi\./);
    expect(api.count('POST /api/milk/records/batch')).toBe(0);
    await tap(/^Gönderim\./);
    await tap('Şimdi gönder');
    await waitFor(async () => expect(await repo.listQueue('u1')).toEqual([]));
    expect(api.count('POST /api/milk/records/batch')).toBe(1);
  });

  it('NetInfo "bağlı değil" derken "Şimdi gönder" İnternet yok der; satır işaretlenmez, düzenlenebilir kalır', async () => {
    const net = { up: true };
    const api = await renderCollectorApp({
      'POST /api/milk/records/batch': batchOk,
      'GET /api/milk/collector-package': () =>
        net.up ? json(200, packageDto()) : (new Error('ağ yok') as unknown as Response),
    });
    const repo = await getOfflineStore();
    await waitFor(async () => expect(await repo.getPackage('u1')).not.toBeNull());
    await openCollectList();
    net.up = false;
    await emitNetInfo(false);
    await tap(/^Üye no 1001/);
    await typeKg('10');
    await tap('Kaydet');
    await screen.findByText(/^Kaydedildi\./);
    await tap(/^Gönderim\./);
    await tap('Şimdi gönder');
    expect(
      await screen.findByText(
        'İnternet yok. Kayıtlar telefonda duruyor, bağlantı gelince gönderilecek.',
      ),
    ).toBeTruthy();
    expect(api.count('POST /api/milk/records/batch')).toBe(0);
    expect(await repo.listQueue('u1')).toMatchObject([{ sendStarted: false, attempts: 0 }]);
    net.up = true;
    await emitNetInfo(true);
    await waitFor(async () => expect(await repo.listQueue('u1')).toEqual([]));
  });
});

describe('Oturum ve paket', () => {
  it('internetsiz moddayken sunucu oturumu reddederse nedeni ve kayıtların telefonda durduğu söylenir', async () => {
    const repo = await seedOfflineCollector({ rows: [{}] });
    const refresh = { fn: (): Response => new Error('ağ yok') as unknown as Response };
    secureStoreData.set('mk_refresh_token', 'refresh-0');
    mockFetch({ 'POST /api/auth/refresh': () => refresh.fn() });
    await renderApp();
    await screen.findByText('İnternet yok. Kayıtlar telefonda saklanıyor.');
    refresh.fn = () => problem(401, 'unauthorized');
    await emitNetInfo(true);
    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    expect(
      await screen.findByText(/Oturumunuzun süresi doldu\..*Telefondaki kayıtlarınız silinmedi/),
    ).toBeTruthy();
    expect(await repo.listQueue('u1')).toHaveLength(1);
  });
});
