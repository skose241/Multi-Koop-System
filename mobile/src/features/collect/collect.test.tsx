import NetInfo from '@react-native-community/netinfo';
import { act, fireEvent } from '@testing-library/react-native';
import { json, problem } from '../../test/fetchMock';
import { freezeDate, renderFarmerApp } from '../../test/farmerApp';
import { getOfflineStore } from '../../offline/store';
import { sqliteFaults } from '../../test/nodeSqlite';
import { batchCreated, packageDto, pkgRecord } from '../../test/collectFixtures';
import {
  emitNetInfo,
  openCollectList,
  renderCollectorApp,
  screen,
  tap,
  typeKg,
  waitFor,
} from '../../test/collectApp';

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => jest.useRealTimers());

const queueOf = async () => (await getOfflineStore()).listQueue('u1');

describe('Ana sayfa kartı', () => {
  it('süt kaydı izni olana (hanesi olmasa bile) görünür; izni olmayana görünmez', async () => {
    await renderCollectorApp();
    expect(await screen.findByLabelText(/^Süt toplama\./)).toBeTruthy();
    expect(await screen.findByText('Bugün Sabah: 0 / 3 hane girildi')).toBeTruthy();
    expect(screen.getByText('Gönderilmeyi bekleyen: 0')).toBeTruthy();
  });

  it('izni olmayan kullanıcıda kart yok ve paket indirilmez', async () => {
    const api = await renderFarmerApp({});
    expect(screen.queryByLabelText(/^Süt toplama\./)).toBeNull();
    expect(api.count('GET /api/milk/collector-package')).toBe(0);
  });
});

describe('Kayıt girişi (çevrimiçi)', () => {
  it('paket inerken gönderilen kayıt, eski paketle "Girilmedi" durumuna dönmez', async () => {
    // Önceki testlerin kapanmış uygulamalarının dinleyicileri bu testin isteklerine karışmasın.
    (NetInfo.addEventListener as jest.Mock).mockClear();
    let calls = 0;
    let releaseOld!: () => void;
    const oldArrives = new Promise<void>((r) => (releaseOld = r));
    const recorded = pkgRecord({ householdId: 'h2', kg: 12.5, recordedByMe: true });
    const api = await renderCollectorApp({
      'GET /api/milk/collector-package': async () => {
        calls += 1;
        if (calls === 1) return json(200, packageDto());
        if (calls === 2) {
          await oldArrives; // sunucu yanıtı kayıttan ÖNCE hazırladı, telefona sonra ulaştı
          return json(200, packageDto());
        }
        return json(200, packageDto({ records: [recorded] }));
      },
      'POST /api/milk/records/batch': (req) =>
        json(200, batchCreated((req.body as { items: never[] }).items)),
    });
    await openCollectList();
    await screen.findByText('Kalan hane: 3 / 3');
    freezeDate('2026-12-10T09:05:00Z'); // dakikada bir sınırı dolsun
    await emitNetInfo(true);
    await waitFor(() => expect(calls).toBe(2));
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1002/));
    await typeKg('12,5');
    await tap('Kaydet');
    await waitFor(() => expect(api.count('POST /api/milk/records/batch')).toBe(1));
    await waitFor(async () => expect(await queueOf()).toEqual([]));
    await act(async () => releaseOld());
    await waitFor(() => expect(calls).toBe(3));
    expect(await screen.findByText('Kalan hane: 2 / 3')).toBeTruthy();
    const pkg = await (await getOfflineStore()).getPackage('u1');
    expect(pkg?.records).toHaveLength(1);
  });

  it('arama Türkçe harf duyarsız; kayıt telefona yazılır, gönderilir ve "Gönderildi" görünür', async () => {
    const api = await renderCollectorApp({
      'POST /api/milk/records/batch': (req) =>
        json(200, batchCreated((req.body as { items: never[] }).items)),
    });
    await openCollectList();
    expect(screen.getByText('Kalan hane: 3 / 3')).toBeTruthy();
    fireEvent.changeText(await screen.findByLabelText('Hane ara'), 'ISIK sahin');
    expect(await screen.findByText('Işık Şahin')).toBeTruthy();
    expect(screen.queryByText('Ali Yılmaz')).toBeNull();
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1002/));

    await typeKg('12,5');
    await tap('Kaydet');
    expect(await screen.findByText(/^Kaydedildi\. 1002 Işık Şahin: 12,5 kg/)).toBeTruthy();
    await waitFor(() => expect(api.count('POST /api/milk/records/batch')).toBe(1));
    const sent = (
      api.of('POST /api/milk/records/batch')[0]!.body as { items: Record<string, unknown>[] }
    ).items;
    expect(sent).toHaveLength(1);
    expect(sent[0]).toMatchObject({
      householdId: 'h2',
      collectionDate: '2026-12-10',
      session: 'Morning',
      kg: 12.5,
      source: 'Manual',
      deviceReadingId: null,
    });
    expect(sent[0]!.clientId).toMatch(/^[0-9a-f-]{36}$/);
    await waitFor(async () => expect(await queueOf()).toEqual([]));
    expect(await screen.findByText('Gönderildi')).toBeTruthy();
    expect(screen.getByText('Kalan hane: 2 / 3')).toBeTruthy();
    expect(screen.getByText('Toplam: 12,5 kg')).toBeTruthy();
  });

  it('çift dokunuş TEK kayıt üretir', async () => {
    const api = await renderCollectorApp({
      'POST /api/milk/records/batch': (req) =>
        json(200, batchCreated((req.body as { items: never[] }).items)),
    });
    await openCollectList();
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    await typeKg('7');
    await screen.findByLabelText('Kaydet');
    // Aynı anda üç dokunuş (tek `act` içinde, gerçek çift dokunuş gibi arka arkaya).
    const el = await screen.findByLabelText('Kaydet');
    const event = { stopPropagation: () => undefined, nativeEvent: {} };
    const press = () => (el.props.onClick as (e: unknown) => void)(event);
    await act(async () => {
      press();
      press();
      press();
    });
    await screen.findByText(/^Kaydedildi\./);
    await waitFor(() => expect(api.count('POST /api/milk/records/batch')).toBe(1));
    const items = (api.of('POST /api/milk/records/batch')[0]!.body as { items: unknown[] }).items;
    expect(items).toHaveLength(1);
  });

  it('veritabanı yazma hatasında kullanıcıya açıkça söylenir ve yazılan değer ekranda kalır', async () => {
    await renderCollectorApp({
      'POST /api/milk/records/batch': (req) =>
        json(200, batchCreated((req.body as { items: never[] }).items)),
    });
    await openCollectList();
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    await typeKg('9,25');
    sqliteFaults.failWrites = 1;
    sqliteFaults.match = /INSERT INTO queue/;
    await tap('Kaydet');
    expect(await screen.findByText(/KAYIT TELEFONA YAZILAMADI/)).toBeTruthy();
    expect(screen.getByTestId('kg-input').props.value).toBe('9,25');
    expect(await queueOf()).toEqual([]);
    await tap('Kaydet');
    expect(await screen.findByText(/^Kaydedildi\./)).toBeTruthy();
  });

  it('geçersiz miktar kaydedilmez: sıfır, 3 ondalıktan fazla, üst sınır', async () => {
    await renderCollectorApp();
    await openCollectList();
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    for (const [text, message] of [
      ['0', 'Miktar sıfırdan büyük olmalı.'],
      ['1,2345', 'En çok 3 ondalık yazabilirsiniz. Örnek: 12,5'],
      ['2500', 'En çok 2.000 kg yazabilirsiniz.'],
      ['', 'Miktarı yazın.'],
    ] as const) {
      await typeKg(text);
      await tap('Kaydet');
      expect(await screen.findByText(message)).toBeTruthy();
    }
    expect(await queueOf()).toEqual([]);
  });

  it('alışılmadık yüksek değerde onay istenir; "Hayır" kaydetmez, "Evet" kaydeder', async () => {
    await renderCollectorApp(
      {
        'POST /api/milk/records/batch': (req) =>
          json(200, batchCreated((req.body as { items: never[] }).items)),
      },
      {
        packageBody: {
          records: [
            pkgRecord({
              id: 's9',
              householdId: 'h2',
              kg: 20,
              collectionDate: '2026-12-09',
              memberNo: '1002',
              displayName: 'Işık Şahin',
            }),
          ],
        },
      },
    );
    await openCollectList();
    // h1: kayıt yok -> 200 kg üstü onay ister
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    await typeKg('250');
    await tap('Kaydet');
    expect(await screen.findByText('Değer çok yüksek görünüyor')).toBeTruthy();
    await tap('Hayır, düzelteyim');
    expect(await queueOf()).toEqual([]);
    await tap('Kaydet');
    await tap('Evet, doğru');
    expect(await screen.findByText(/^Kaydedildi\./)).toBeTruthy();
  });

  it('"Kaydet, sıradaki hane" güzergahta girilmemiş sonraki haneye geçer', async () => {
    await renderCollectorApp({
      'POST /api/milk/records/batch': (req) =>
        json(200, batchCreated((req.body as { items: never[] }).items)),
    });
    await openCollectList();
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    await typeKg('11');
    await tap('Kaydet, sıradaki hane');
    expect(await screen.findByText('Üye no: 1002')).toBeTruthy();
    expect(screen.getByText(/^Kaydedildi\. 1001 Ali Yılmaz: 11 kg/)).toBeTruthy();
  });
});

describe('Cihazdan oku', () => {
  it('okunan değer Cihaz olarak gider; kullanıcı değiştirirse Elle olur', async () => {
    const api = await renderCollectorApp({
      'GET /api/milk/device-reading': () =>
        json(200, { kg: 23.5, measuredAt: '2026-12-10T08:59:00Z', readingId: 'rd-77' }),
      'POST /api/milk/records/batch': (req) =>
        json(200, batchCreated((req.body as { items: never[] }).items)),
    });
    await openCollectList();
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    await tap('Cihazdan oku');
    await waitFor(() => expect(screen.getByTestId('kg-input').props.value).toBe('23,5'));
    await tap('Kaydet');
    await waitFor(() => expect(api.count('POST /api/milk/records/batch')).toBe(1));
    expect(
      (api.of('POST /api/milk/records/batch')[0]!.body as { items: unknown[] }).items[0],
    ).toMatchObject({
      source: 'Device',
      deviceReadingId: 'rd-77',
      kg: 23.5,
    });

    await fireEvent.press(await screen.findByLabelText(/^Üye no 1002/));
    await tap('Cihazdan oku');
    await waitFor(() => expect(screen.getByTestId('kg-input').props.value).toBe('23,5'));
    await typeKg('24');
    await tap('Kaydet');
    await waitFor(() => expect(api.count('POST /api/milk/records/batch')).toBe(2));
    expect(
      (api.of('POST /api/milk/records/batch')[1]!.body as { items: unknown[] }).items[0],
    ).toMatchObject({
      source: 'Manual',
      deviceReadingId: null,
      kg: 24,
    });
  });

  it('cihaz 503 verirse elle girişe yönlendirir', async () => {
    await renderCollectorApp({
      'GET /api/milk/device-reading': () => problem(503, 'device_unavailable', 'Cihaz yok'),
    });
    await openCollectList();
    await fireEvent.press(await screen.findByLabelText(/^Üye no 1001/));
    await tap('Cihazdan oku');
    expect(await screen.findByText('Cihaz şu an okunamıyor. Değeri elle yazın.')).toBeTruthy();
  });
});
