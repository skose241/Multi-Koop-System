import { fireEvent } from '@testing-library/react-native';
import { getOfflineStore } from '../../offline/store';
import { json, problem } from '../../test/fetchMock';
import { freezeDate } from '../../test/farmerApp';
import { pkgRecord } from '../../test/collectFixtures';
import { packageDto } from '../../test/collectFixtures';
import {
  openCollectList,
  seedOfflineCollector,
  renderCollectorApp,
  screen,
  tap,
  typeKg,
  waitFor,
} from '../../test/collectApp';

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => jest.useRealTimers());

const mine = pkgRecord({
  id: 'srv-77',
  clientId: 'c-77',
  recordedByMe: true,
  canCorrect: true,
  kg: 10,
});

async function openCorrect(routes: Parameters<typeof renderCollectorApp>[0]) {
  const holder = { records: [mine] as unknown[] };
  const api = await renderCollectorApp(
    {
      'GET /api/milk/collector-package': () =>
        json(200, {
          serverTime: '2026-12-10T09:00:00+00:00',
          today: '2026-12-10',
          maxBackdateDays: 2,
          maxKgPerSession: 2000,
          maxBatchSize: 200,
          routes: [{ id: 'r1', name: 'Merkez', householdIds: ['h1', 'h2'] }],
          households: [
            { id: 'h1', memberNo: '1001', displayName: 'Ali Yılmaz' },
            { id: 'h2', memberNo: '1002', displayName: 'Işık Şahin' },
          ],
          records: holder.records,
        }),
      ...routes,
    },
    {},
  );
  await openCollectList();
  await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
  await tap('Düzelt');
  await screen.findByText('Şimdiki değer: 10 kg');
  return { api, holder };
}

describe('Gönderilmiş kaydı düzeltme', () => {
  it('yeni kg + gerekçe gönderilir; başarıda paket yenilenir', async () => {
    const { api, holder } = await openCorrect({
      'POST /api/milk/records/srv-77/correct': () => json(200, {}),
    });
    holder.records = [{ ...mine, kg: 12 }];
    await tap('Yanlış okundu');
    await typeKg('12', 'correct-kg-input');
    await tap('Düzeltmeyi kaydet');
    expect(await screen.findByText('Düzeltildi: 12 kg.')).toBeTruthy();
    const body = api.of('POST /api/milk/records/srv-77/correct')[0]!.body;
    expect(body).toEqual({ newKg: 12, reason: 'Yanlış okundu' });
    await waitFor(async () =>
      expect((await (await getOfflineStore()).getPackage('u1'))?.records[0]?.kg).toBe('12'),
    );
  });

  it('gerekçe zorunlu (en az 3 harf); aynı değer reddedilir; istek gitmez', async () => {
    const { api } = await openCorrect({
      'POST /api/milk/records/srv-77/correct': () => json(200, {}),
    });
    await typeKg('12', 'correct-kg-input');
    await tap('Düzeltmeyi kaydet');
    expect(await screen.findByText('Gerekçe en az 3 harf olmalı.')).toBeTruthy();
    fireEvent.changeText(screen.getByTestId('reason-input'), 'ab');
    await tap('Düzeltmeyi kaydet');
    expect(await screen.findByText('Gerekçe en az 3 harf olmalı.')).toBeTruthy();
    fireEvent.changeText(screen.getByTestId('reason-input'), 'Yanlış yazıldı');
    await typeKg('10', 'correct-kg-input');
    await tap('Düzeltmeyi kaydet');
    expect(await screen.findByText(/mevcut değerle aynı/)).toBeTruthy();
    expect(api.count('POST /api/milk/records/srv-77/correct')).toBe(0);
  });

  it('sunucu reddederse nedeni gösterilir', async () => {
    await openCorrect({
      'POST /api/milk/records/srv-77/correct': () =>
        problem(403, 'forbidden', 'Süre geçti; muhasebeye başvurun.'),
    });
    await tap('Yanlış yazıldı');
    await typeKg('12', 'correct-kg-input');
    await tap('Düzeltmeyi kaydet');
    expect(await screen.findByText('Süre geçti; muhasebeye başvurun.')).toBeTruthy();
  });

  it('yanıt kaybolursa körlemesine tekrarlanmaz: paket yenilenir, sonuç okunur (yapılmış)', async () => {
    const { api, holder } = await openCorrect({
      'POST /api/milk/records/srv-77/correct': () => new Error('ağ') as unknown as Response,
    });
    holder.records = [{ ...mine, kg: 12 }]; // sunucu düzeltmeyi uygulamış
    await tap('Yanlış okundu');
    await typeKg('12', 'correct-kg-input');
    await tap('Düzeltmeyi kaydet');
    expect(await screen.findByText('Düzeltildi: 12 kg.')).toBeTruthy();
    expect(api.count('POST /api/milk/records/srv-77/correct')).toBe(1);
  });

  it('yanıt kaybolur ve düzeltme yapılmamışsa kullanıcıya söylenir (tekrar bilinçli yapılır)', async () => {
    const { api } = await openCorrect({
      'POST /api/milk/records/srv-77/correct': () => new Error('ağ') as unknown as Response,
    });
    await tap('Yanlış okundu');
    await typeKg('12', 'correct-kg-input');
    await tap('Düzeltmeyi kaydet');
    expect(
      await screen.findByText('Düzeltme yapılmamış görünüyor. İsterseniz tekrar deneyin.'),
    ).toBeTruthy();
    expect(api.count('POST /api/milk/records/srv-77/correct')).toBe(1);
  });

  it('yanıt kaybolur ve sonuç da okunamazsa yeni düzeltme kilitlenir; "Durumu kontrol et" ile açılır', async () => {
    let up = true;
    const { api, holder } = await openCorrect({
      'POST /api/milk/records/srv-77/correct': () => {
        up = false;
        return new Error('ağ') as unknown as Response;
      },
    });
    // Düzeltme isteğinden sonra paket de indirilemiyor.
    const before = api.count('GET /api/milk/collector-package');
    const original = global.fetch;
    global.fetch = (async (input: RequestInfo | URL, init?: RequestInit) => {
      if (!up && String(input).includes('collector-package')) throw new Error('ağ');
      return original(input, init);
    }) as typeof fetch;
    await tap('Yanlış okundu');
    await typeKg('12', 'correct-kg-input');
    await tap('Düzeltmeyi kaydet');
    expect(await screen.findByText(/Aynı düzeltmeyi tekrar göndermeyin/)).toBeTruthy();
    expect(screen.queryByLabelText('Düzeltmeyi kaydet')).toBeNull();
    expect(api.count('POST /api/milk/records/srv-77/correct')).toBe(1);
    // Bağlantı döner; sunucu düzeltmeyi uygulamıştı.
    up = true;
    holder.records = [{ ...mine, kg: 12 }];
    await tap('Durumu kontrol et');
    expect(await screen.findByText('Düzeltme yapılmış. Kayıt güncel.')).toBeTruthy();
    expect(api.count('POST /api/milk/records/srv-77/correct')).toBe(1);
    expect(api.count('GET /api/milk/collector-package')).toBeGreaterThan(before);
  });

  it('düzeltilemeyen kayıtta (canCorrect=false) "Düzelt" düğmesi yok, yönlendirme var', async () => {
    await renderCollectorApp(
      {
        'GET /api/milk/collector-package': () =>
          json(200, {
            serverTime: '2026-12-10T09:00:00+00:00',
            today: '2026-12-10',
            maxBackdateDays: 2,
            maxKgPerSession: 2000,
            maxBatchSize: 200,
            routes: [{ id: 'r1', name: 'Merkez', householdIds: ['h1'] }],
            households: [{ id: 'h1', memberNo: '1001', displayName: 'Ali Yılmaz' }],
            records: [{ ...mine, canCorrect: false }],
          }),
      },
      {},
    );
    await openCollectList();
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    expect(await screen.findByText(/Bu kaydı siz düzeltemezsiniz/)).toBeTruthy();
    expect(screen.queryByLabelText('Düzelt')).toBeNull();
  });
});

describe('Çakışmadan düzeltmeye yönlendirme', () => {
  it('kaydı siz girdiyseniz ve değer farklıysa "Düzeltmeye git"; başarıda sorunlu satır kapanır', async () => {
    const repo = await seedOfflineCollector({ rows: [{ householdId: 'h1', kg: '8' }] });
    const [row] = await repo.listQueue('u1');
    await repo.resolveConflict(
      'u1',
      row!.clientId,
      { id: 'srv-77', kg: '10', recordedByMe: true },
      {
        id: 'srv-77',
        clientId: null,
        householdId: 'h1',
        memberNo: '1001',
        displayName: 'Ali Yılmaz',
        collectionDate: '2026-12-10',
        session: 'Morning',
        kg: '10',
        recordedByMe: true,
        isOffRoute: false,
        isCorrected: false,
        canCorrect: true,
      },
      'm',
    );
    // Sunucu paketinde de kayıt var (paket yenilenince korunur).
    await renderCollectorApp(
      {
        'GET /api/milk/collector-package': () => json(200, packageDto({ records: [mine] })),
        'POST /api/milk/records/srv-77/correct': () => json(200, {}),
      },
      {},
    );
    await openCollectList();
    await fireEvent.press(await screen.findByLabelText(/^Gönderim\./));
    expect(await screen.findByText('Sistemdeki: 10 kg')).toBeTruthy();
    await tap('Düzeltmeye git');
    await screen.findByText('Şimdiki değer: 10 kg');
    expect(screen.getByTestId('correct-kg-input').props.value).toBe('8');
    await tap('Yanlış yazıldı');
    await tap('Düzeltmeyi kaydet');
    expect(await screen.findByText('Düzeltildi: 8 kg.')).toBeTruthy();
    await waitFor(async () => expect(await repo.listQueue('u1')).toEqual([]));
  });
});
