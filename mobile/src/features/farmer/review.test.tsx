import { act, fireEvent, screen, waitFor } from '@testing-library/react-native';
import { BarChart } from 'react-native-gifted-charts';
import { json } from '../../test/fetchMock';
import { SCREEN_MARK, freezeDate, openFromHome, renderFarmerApp } from '../../test/farmerApp';
import {
  animal,
  balanceOverview,
  check,
  entry,
  household,
  milkDay,
  milkReport,
  notification,
  notifications,
  period,
  priceItem,
  statement,
  summary,
  vetRecord,
} from '../../test/fixtures';
import { press } from '../../test/renderApp';

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => {
  jest.useRealTimers();
  jest.restoreAllMocks();
});

const closed = (id: string, start: string, end: string, closing: string) => ({
  period: period(id, start, end, 'Closed'),
  summary: summary({ closingBalance: closing }),
});
const open = (id: string, start: string, end: string, closing: string) => ({
  period: period(id, start, end, 'Open'),
  summary: summary({ closingBalance: closing }),
});
const overview = (over: Record<string, unknown>) => ({ ...balanceOverview(), ...over });
const balanceRoute = (body: unknown) => ({
  'GET /api/ledger/households/h1/balance': () => json(200, body),
});

describe('Ana sayfa bakiye kartı: dönem yokken', () => {
  it('şimdiki dönem yoksa en son dönem "Son dönem bakiyesi" olarak tarihleriyle gösterilir ("Bakiye yok" denmez)', async () => {
    await renderFarmerApp(
      balanceRoute(
        overview({
          currentPeriod: null,
          current: summary({ closingBalance: '0.00' }),
          previous: [closed('p1', '2026-11-01', '2026-11-30', '-75.00')],
        }),
      ),
    );
    expect(await screen.findByText('Son dönem bakiyesi')).toBeTruthy();
    expect(screen.getByText('01.11.2026 - 30.11.2026')).toBeTruthy();
    expect(screen.getByText('75,00 ₺')).toBeTruthy();
    expect(screen.getByText('Borcunuz var')).toBeTruthy();
    expect(screen.queryByText('Bakiye yok')).toBeNull();
  });

  it('hiç dönem yoksa "Henüz dönem yok"', async () => {
    await renderFarmerApp(
      balanceRoute(
        overview({
          currentPeriod: null,
          current: summary({ closingBalance: '0.00' }),
          previous: [],
        }),
      ),
    );
    expect(await screen.findByText('Henüz dönem yok.')).toBeTruthy();
    expect(screen.queryByText('Bakiye yok')).toBeNull();
    expect(await screen.findByLabelText(/^Bu dönemki bakiye\. Henüz dönem yok/)).toBeTruthy();
  });

  it('kapanmamış önceki dönem ikinci satırda ayrıca yazılır; tutarlar toplanmaz', async () => {
    await renderFarmerApp(
      balanceRoute(
        overview({
          current: summary({ closingBalance: '100.00' }),
          previous: [
            open('p0', '2026-11-01', '2026-11-30', '250.00'),
            closed('p-1', '2026-10-01', '2026-10-31', '10.00'),
          ],
        }),
      ),
    );
    expect(await screen.findByText('100,00 ₺')).toBeTruthy();
    expect(
      screen.getByText(
        'Önceki dönem (01.11.2026 - 30.11.2026) henüz kapanmadı: Alacağınız var: 250,00 ₺. Bu tutar yukarıdaki bakiyeye dahil değildir.',
      ),
    ).toBeTruthy();
    expect(screen.queryByText('350,00 ₺')).toBeNull();
    // Etiket de aynı bilgiyi söyler.
    expect(
      await screen.findByLabelText(
        /Önceki dönem 01\.11\.2026 - 30\.11\.2026 henüz kapanmadı: Alacağınız var: 250,00 ₺/,
      ),
    ).toBeTruthy();
  });

  it('kapanmamış önceki dönemin bakiyesi sıfırsa satır gösterilmez; kapalı dönem için de gösterilmez', async () => {
    await renderFarmerApp(
      balanceRoute(
        overview({
          previous: [
            open('p0', '2026-11-01', '2026-11-30', '0.00'),
            closed('p-1', '2026-10-01', '2026-10-31', '10.00'),
          ],
        }),
      ),
    );
    await screen.findByText('3.799,50 ₺');
    expect(screen.queryByText(/henüz kapanmadı/)).toBeNull();
  });
});

describe('Cari hesap: dönem bayrakları, ödeme satırı, tutar işareti', () => {
  const previous = [closed('p-old', '2026-11-01', '2026-11-30', '-150.00')];

  async function openLedger(routes: Record<string, (req: never) => Response | Promise<Response>>) {
    const api = await renderFarmerApp(routes as never);
    await openFromHome(/^(Bu dönemki|Son dönem) bakiye/, SCREEN_MARK.ledger);
    return api;
  }

  it('"(şimdiki dönem)" yalnızca currentPeriod ile eşleşen dönemde yazılır', async () => {
    await openLedger({
      ...balanceRoute(overview({ previous })),
      'GET /api/ledger/households/h1/statement': ((req: { query: URLSearchParams }) =>
        json(
          200,
          statement([entry()], 1, 1, {
            period:
              req.query.get('periodId') === 'p-old'
                ? period('p-old', '2026-11-01', '2026-11-30', 'Closed')
                : period(),
          }),
        )) as never,
    });
    expect(await screen.findByText('01.12.2026 - 31.12.2026 (şimdiki dönem)')).toBeTruthy();
    await press('Önceki dönem');
    expect(await screen.findByText('01.11.2026 - 30.11.2026')).toBeTruthy();
    expect(screen.queryByText(/şimdiki dönem/)).toBeNull();
  });

  it('şimdiki dönem yokken en son dönem açılır, "şimdiki" yazılmaz, eski döneme gidilebilir', async () => {
    const api = await openLedger({
      ...balanceRoute(
        overview({
          currentPeriod: null,
          current: summary({ closingBalance: '0.00' }),
          previous: [
            closed('p-nov', '2026-11-01', '2026-11-30', '-150.00'),
            closed('p-oct', '2026-10-01', '2026-10-31', '20.00'),
          ],
        }),
      ),
      'GET /api/ledger/households/h1/statement': ((req: { query: URLSearchParams }) => {
        const id = req.query.get('periodId');
        if (!id) return json(200, { ...statement([]), period: null });
        return json(
          200,
          statement([entry()], 1, 1, {
            period:
              id === 'p-nov'
                ? period('p-nov', '2026-11-01', '2026-11-30', 'Closed')
                : period('p-oct', '2026-10-01', '2026-10-31', 'Closed'),
          }),
        );
      }) as never,
    });
    expect(await screen.findByText('01.11.2026 - 30.11.2026')).toBeTruthy();
    expect(screen.queryByText(/şimdiki/)).toBeNull();
    await press('Önceki dönem');
    expect(await screen.findByText('01.10.2026 - 31.10.2026')).toBeTruthy();
    const ids = api
      .of('GET /api/ledger/households/h1/statement')
      .map((r) => r.query.get('periodId'));
    expect(ids).toContain('p-nov');
    expect(ids).toContain('p-oct');
    await press('Sonraki dönem');
    expect(await screen.findByText('01.11.2026 - 30.11.2026')).toBeTruthy();
  });

  it('ödeme kalemi "Ödeme alındı", ters kaydı "Ödeme düzeltmesi"; özet satırlarında çift eksi yok', async () => {
    await openLedger({
      ...balanceRoute(overview({ previous })),
      'GET /api/ledger/households/h1/statement': (() =>
        json(
          200,
          statement(
            [
              entry({
                id: 'pay',
                category: 'Payout',
                categoryLabel: 'Ödeme',
                direction: 'Debit',
                signedAmount: '-500.00',
                amount: '500.00',
                quantity: null,
                unit: null,
                unitPrice: null,
              }),
              entry({
                id: 'pay-rev',
                category: 'Payout',
                categoryLabel: 'Ödeme',
                direction: 'Credit',
                signedAmount: '500.00',
                reversesEntryId: 'pay',
                reversesEntryOccurredAt: '2026-12-05T08:00:00+00:00',
                quantity: null,
                unit: null,
                unitPrice: null,
              }),
            ],
            2,
            1,
            { summary: summary({ deductions: '-50.00', payouts: '0.00', carryIn: '-0.001' }) },
          ),
        )) as never,
    });
    expect(await screen.findByText('Ödeme alındı: 500,00 ₺')).toBeTruthy();
    expect(screen.getByText('Ödeme düzeltmesi: 500,00 ₺')).toBeTruthy();
    expect(screen.queryByText('Borç: -500,00 ₺')).toBeNull();
    // Net kesinti eksi (kapalı dönemdeki kesintinin düzeltmesi): hanenin lehine, artı yazılır.
    expect(screen.getByText('+50,00 ₺')).toBeTruthy();
    expect(screen.queryByText(/--/)).toBeNull();
    expect(screen.queryByText(/-0,00/)).toBeNull();
  });

  it('sayfalar arası yinelenen kayıt tek kez görünür', async () => {
    await openLedger({
      ...balanceRoute(overview({ previous })),
      'GET /api/ledger/households/h1/statement': ((req: { query: URLSearchParams }) =>
        req.query.get('page') === '2'
          ? json(
              200,
              statement([entry({ id: 'e1' }), entry({ id: 'e2', description: 'İkinci' })], 3, 2),
            )
          : json(
              200,
              statement(
                [
                  entry({ id: 'e1', description: 'Birinci' }),
                  entry({ id: 'e0', description: 'Sıfırıncı' }),
                ],
                3,
                1,
              ),
            )) as never,
    });
    await screen.findByText('Birinci');
    await act(async () => {
      fireEvent(screen.getByTestId('infinite-list'), 'endReached');
    });
    expect(await screen.findByText('İkinci')).toBeTruthy();
    expect(screen.getAllByText('Birinci')).toHaveLength(1);
  });
});

describe('Süt: son 7 gün grafiği ay listesinden bağımsız', () => {
  it("ayın 2'sinde grafik için ayrı (son 7 gün) istek atılır; önceki aya taşan günler grafikte görünür", async () => {
    freezeDate('2026-12-02T09:00:00Z');
    const bar = BarChart as unknown as jest.Mock;
    bar.mockClear();
    const api = await renderFarmerApp({
      ...balanceRoute(balanceOverview()),
      'GET /api/milk/households/h1/report': (req) =>
        req.query.get('from') === '2026-11-26'
          ? json(
              200,
              milkReport(
                [
                  milkDay({
                    date: '2026-11-30',
                    totalKg: '40',
                    morningKg: '40',
                    morningRecordId: 'a',
                  }),
                  milkDay({
                    date: '2026-12-01',
                    totalKg: '35',
                    morningKg: '35',
                    morningRecordId: 'b',
                  }),
                ],
                { from: '2026-11-26', to: '2026-12-02' },
              ),
            )
          : json(
              200,
              milkReport([
                milkDay({
                  date: '2026-12-01',
                  totalKg: '35',
                  morningKg: '35',
                  morningRecordId: 'b',
                }),
              ]),
            ),
    });
    await openFromHome(/^Bugünkü süt\. /, SCREEN_MARK.milk);
    await waitFor(() => expect(bar).toHaveBeenCalled()); // veri gelip grafik çizildi (yüklenirken de başlık görünür)
    const reqs = api.of('GET /api/milk/households/h1/report');
    expect(
      reqs.some((r) => r.query.get('from') === '2026-12-01' && r.query.get('to') === '2026-12-02'),
    ).toBe(true);
    expect(
      reqs.some((r) => r.query.get('from') === '2026-11-26' && r.query.get('to') === '2026-12-02'),
    ).toBe(true);
    const data = bar.mock.calls.at(-1)![0].data as { value: number }[];
    expect(data.map((d) => d.value)).toEqual([0, 0, 0, 0, 40, 35, 0]);
  });

  it('önceki ay seçilince grafik gösterilmez', async () => {
    await renderFarmerApp({
      ...balanceRoute(balanceOverview()),
      'GET /api/milk/households/h1/report': () => json(200, milkReport([milkDay()])),
    });
    await openFromHome(/^Bugünkü süt\. /, SCREEN_MARK.milk);
    await screen.findByText('Son 7 gün (kg)');
    await press('Önceki ay');
    await screen.findByText('Kasım 2026');
    expect(screen.queryByText('Son 7 gün (kg)')).toBeNull();
  });

  it('dar ekranda eksen etiketi yalnızca gün numarasıdır, yazı ölçeği sınırlıdır', async () => {
    // eslint-disable-next-line @typescript-eslint/no-require-imports
    const RN = require('react-native') as typeof import('react-native');
    (
      jest.spyOn(RN, 'useWindowDimensions', 'get' as never) as unknown as jest.SpyInstance
    ).mockReturnValue((() => ({ width: 360, height: 640, scale: 2, fontScale: 1.3 })) as never);
    const bar = BarChart as unknown as jest.Mock;
    bar.mockClear();
    await renderFarmerApp({
      ...balanceRoute(balanceOverview()),
      'GET /api/milk/households/h1/report': () =>
        json(200, milkReport([milkDay({ date: '2026-12-09' })])),
    });
    await openFromHome(/^Bugünkü süt\. /, SCREEN_MARK.milk);
    await waitFor(() => expect(bar).toHaveBeenCalled());
    const data = bar.mock.calls.at(-1)![0].data as {
      labelComponent: () => React.ReactElement<{ text: string }>;
    }[];
    const label = data[6]!.labelComponent();
    expect(label.props.text).toBe('10');
  });
});

describe('Ekran okuyucu etiketleri görünen bilgiyi söyler', () => {
  it('ana sayfa: veteriner kartı küpe no ve toplam, fiyat kartı süt fiyatı', async () => {
    await renderFarmerApp({
      ...balanceRoute(balanceOverview()),
      'GET /api/vet/my/upcoming-checks': () =>
        json(200, [check(), check({ recordId: 'v2', checkDate: '2026-12-15' })]),
      'GET /api/vet/my/animals': () =>
        json(200, { items: [], page: 1, pageSize: 1, totalCount: 2 }),
      'GET /api/prices/items': () => json(200, [priceItem()]),
    });
    expect(
      await screen.findByLabelText(
        'Yaklaşan veteriner kontrolü. 15.12.2026 Aşı, küpe no TR0001. Toplam 2 yaklaşan kontrol. Açmak için dokunun',
      ),
    ).toBeTruthy();
    expect(
      await screen.findByLabelText('Fiyatlar. Süt: 20,50 ₺ / kg. Açmak için dokunun'),
    ).toBeTruthy();
    expect(
      await screen.findByLabelText('Hayvanlarım. 2 aktif hayvanınız var. Açmak için dokunun'),
    ).toBeTruthy();
  });

  it('süt gün kartı düğmesi tarihi de söyler; hayvan kartı ad ve cinsiyeti söyler', async () => {
    await renderFarmerApp({
      ...balanceRoute(balanceOverview()),
      'GET /api/milk/households/h1/report': () =>
        json(200, milkReport([milkDay({ date: '2026-12-09' })])),
      'GET /api/vet/my/animals': () =>
        json(200, { items: [animal()], page: 1, pageSize: 20, totalCount: 1 }),
    });
    await openFromHome(/^Bugünkü süt\. /, SCREEN_MARK.milk);
    expect(
      await screen.findByLabelText('09.12.2026, Sabah 12,5 kg. Ayrıntı için dokunun'),
    ).toBeTruthy();
  });

  it('bildirim kartı: okunmadı/okundu, başlık, metin, tarih', async () => {
    await renderFarmerApp({
      'GET /api/notifications': () =>
        json(200, notifications([notification({ createdAt: '2026-12-10T05:00:00+00:00' })])),
    });
    await openFromHome(/^Bildirimler/, SCREEN_MARK.notifications);
    expect(
      await screen.findByLabelText(
        'Okunmadı. Süt kaydı girildi. Sabah sütünüz kaydedildi.. 10.12.2026 08:00. Süt ekranına git',
      ),
    ).toBeTruthy();
  });

  it('hayvan listesi kartı küpe no, tür, ad, cinsiyet ve durumu söyler', async () => {
    await renderFarmerApp({
      'GET /api/vet/my/animals': () =>
        json(200, { items: [animal()], page: 1, pageSize: 20, totalCount: 1 }),
    });
    await openFromHome(/^Hayvanlarım/, SCREEN_MARK.animals);
    expect(
      await screen.findByLabelText(
        'Küpe no TR0001, Sığır, Sarıkız, Dişi, Aktif. Ayrıntı için dokunun',
      ),
    ).toBeTruthy();
  });

  it('cari dönem kartı etiketi bakiyeyi söyler', async () => {
    await renderFarmerApp({
      ...balanceRoute(
        overview({ previous: [closed('p-old', '2026-11-01', '2026-11-30', '-150.00')] }),
      ),
      'GET /api/ledger/households/h1/statement': () => json(200, statement([])),
    });
    await openFromHome(/^Bu dönemki bakiye/, SCREEN_MARK.ledger);
    await press('Tüm dönemleri göster');
    expect(
      await screen.findByLabelText(
        'Dönem 01.11.2026 - 30.11.2026. Borcunuz var: 150,00 ₺. Açmak için dokunun',
      ),
    ).toBeTruthy();
  });
});

describe('Bildirimler: güvenlik; hayvan ayrıntısında izin', () => {
  it('security.* bildirimi "Güvenlik" etiketli, bağlantısız', async () => {
    await renderFarmerApp({
      'GET /api/notifications': () =>
        json(
          200,
          notifications([
            notification({
              id: 's1',
              type: 'security.unknown_device_attempt',
              title: 'Güvenlik uyarısı',
              body: 'Bilinmeyen cihaz',
            }),
          ]),
        ),
    });
    await openFromHome(/^Bildirimler/, SCREEN_MARK.notifications);
    expect(await screen.findByText('Güvenlik uyarısı')).toBeTruthy();
    expect(screen.getByText('Güvenlik')).toBeTruthy();
    expect(screen.queryByText(/›$/)).toBeNull();
  });

  const detail = {
    animal: animal(),
    records: [vetRecord()],
    previousHistory: [],
  };

  it('Vet.Records.View.Own izni yoksa tutar ve ödeme satırları görünmez', async () => {
    await renderFarmerApp(
      {
        'GET /api/vet/my/animals': () =>
          json(200, { items: [animal()], page: 1, pageSize: 20, totalCount: 1 }),
        'GET /api/vet/my/animals/a1': () => json(200, detail),
      },
      { permissions: ['Vet.Animals.View.Own'] },
    );
    await openFromHome(/^Hayvanlarım/, SCREEN_MARK.animals);
    await press(/^Küpe no TR0001/);
    expect(await screen.findByText('Aşı yapıldı')).toBeTruthy();
    expect(screen.queryByText('Tutar')).toBeNull();
    expect(screen.queryByText('Kalan borç')).toBeNull();
    expect(screen.queryByText(/Ödeme:/)).toBeNull();
  });

  it('izin varsa tutar ve ödeme görünür', async () => {
    await renderFarmerApp({
      'GET /api/vet/my/animals': () =>
        json(200, { items: [animal()], page: 1, pageSize: 20, totalCount: 1 }),
      'GET /api/vet/my/animals/a1': () => json(200, detail),
    });
    await openFromHome(/^Hayvanlarım/, SCREEN_MARK.animals);
    await press(/^Küpe no TR0001/);
    expect(await screen.findByText('Tutar')).toBeTruthy();
    expect(screen.getByText('Ödeme: Kısmen ödendi')).toBeTruthy();
  });
});

void household;
