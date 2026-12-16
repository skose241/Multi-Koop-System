import { act, fireEvent, screen, waitFor } from '@testing-library/react-native';
import { json, problem, type RecordedRequest } from '../../test/fetchMock';
import { freezeDate, SCREEN_MARK, openFromHome, renderFarmerApp } from '../../test/farmerApp';
import { balanceOverview, entry, period, statement, summary } from '../../test/fixtures';
import { press } from '../../test/renderApp';

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => jest.useRealTimers());

const previous = [
  {
    period: period('p-old', '2026-11-01', '2026-11-30', 'Closed'),
    summary: summary({ closingBalance: '-150.00' }),
  },
];

async function openLedger(
  routes: Record<string, (req: RecordedRequest) => Response | Promise<Response>>,
  waitSummary = true,
) {
  const api = await renderFarmerApp({
    'GET /api/ledger/households/h1/balance': () => json(200, balanceOverview('3799.50', previous)),
    ...routes,
  });
  await openFromHome(/^Bu dönemki bakiye\. /, SCREEN_MARK.ledger);
  if (waitSummary) await screen.findByText('Dönem özeti');
  return api;
}

describe('Cari hesap', () => {
  it('dönem özeti, kalem listesi, miktar × birim fiyat, borç/alacak yazıyla, fatura değil notu', async () => {
    await openLedger({
      'GET /api/ledger/households/h1/statement': () =>
        json(
          200,
          statement([
            entry(),
            entry({
              id: 'e2',
              category: 'ModuleCharge',
              categoryLabel: 'Yem',
              direction: 'Debit',
              signedAmount: '-300.00',
              amount: '300.00',
              unit: 'Bag',
              quantity: '3',
              unitPrice: '100.0000',
              description: 'Süt yemi',
            }),
          ]),
        ),
    });
    expect(await screen.findByText('01.12.2026 - 31.12.2026 (şimdiki dönem)')).toBeTruthy();
    expect(screen.getByText('Devir (önceki dönem)')).toBeTruthy();
    expect(screen.getByText('+5.000,00 ₺')).toBeTruthy(); // süt alacağı (sunucu değeri)
    expect(screen.getByText('-1.200,50 ₺')).toBeTruthy(); // kesintiler
    expect(screen.getByText('Alacağınız var')).toBeTruthy();
    expect(await screen.findByText('12,5 kg × 20,00 ₺')).toBeTruthy();
    expect(screen.getByText('Alacak: +250,00 ₺')).toBeTruthy();
    expect(screen.getByText('3 çuval × 100,00 ₺')).toBeTruthy();
    expect(screen.getByText('Borç: -300,00 ₺')).toBeTruthy();
    expect(screen.getByText('Süt yemi')).toBeTruthy();
    expect(screen.getAllByText('Bu belge fatura değil, işlem dökümüdür.').length).toBeGreaterThan(
      0,
    );
  });

  it('düzeltme kaydı: "Düzeltme kaydı" + düzeltilen kaydın tarihi; ters çevrilen kayıt işaretlenir', async () => {
    await openLedger({
      'GET /api/ledger/households/h1/statement': () =>
        json(
          200,
          statement([
            entry({
              id: 'e3',
              direction: 'Debit',
              signedAmount: '-250.00',
              reversesEntryId: 'e1',
              reversesEntryOccurredAt: '2026-12-05T08:00:00+00:00',
            }),
            entry({ id: 'e1', isReversed: true }),
          ]),
        ),
    });
    expect(await screen.findByText('Düzeltme kaydı · düzeltilen kayıt: 05.12.2026')).toBeTruthy();
    expect(screen.getByText('Ters çevrildi')).toBeTruthy();
  });

  it('sayfalama: listenin sonuna gelince sonraki sayfa istenir; hepsi yüklenince daha fazla istenmez', async () => {
    const api = await openLedger({
      'GET /api/ledger/households/h1/statement': (req) =>
        req.query.get('page') === '2'
          ? json(
              200,
              statement(
                [
                  entry({
                    id: 'e2',
                    categoryLabel: 'Yem',
                    direction: 'Debit',
                    signedAmount: '-10.00',
                  }),
                ],
                2,
                2,
              ),
            )
          : json(200, statement([entry({ id: 'e1' })], 2, 1)),
    });
    await screen.findByText('Alacak: +250,00 ₺');
    expect(api.count('GET /api/ledger/households/h1/statement')).toBe(1);

    await act(async () => {
      fireEvent(screen.getByTestId('infinite-list'), 'endReached');
    });
    expect(await screen.findByText('Borç: -10,00 ₺')).toBeTruthy();
    expect(screen.getByText('Alacak: +250,00 ₺')).toBeTruthy(); // ilk sayfa da duruyor
    expect(api.of('GET /api/ledger/households/h1/statement')[1]!.query.get('page')).toBe('2');
    // En yeni kayıt üstte istenir (her sayfada).
    for (const r of api.of('GET /api/ledger/households/h1/statement'))
      expect(r.query.get('newestFirst')).toBe('true');

    await act(async () => {
      fireEvent(screen.getByTestId('infinite-list'), 'endReached');
    });
    expect(api.count('GET /api/ledger/households/h1/statement')).toBe(2);
  });

  it('boş dönem: "Bu dönemde kayıt yok."', async () => {
    await openLedger({ 'GET /api/ledger/households/h1/statement': () => json(200, statement([])) });
    expect(await screen.findByText('Bu dönemde kayıt yok.')).toBeTruthy();
  });

  it('önceki dönem: balance.previous ile gezilir, ilgili dönem istenir (settlement uçları kullanılmaz)', async () => {
    const api = await openLedger({
      'GET /api/ledger/households/h1/statement': (req) =>
        json(
          200,
          statement([entry()], 1, 1, {
            period:
              req.query.get('periodId') === 'p-old'
                ? period('p-old', '2026-11-01', '2026-11-30', 'Closed')
                : period(),
          }),
        ),
    });
    await press('Önceki dönem');
    await screen.findByText(/^01\.11\.2026 - 30\.11\.2026$/);
    const last = api.of('GET /api/ledger/households/h1/statement').at(-1)!;
    expect(last.query.get('periodId')).toBe('p-old');
    expect(api.requests.some((r) => r.path.startsWith('/api/settlement'))).toBe(false);
    expect(screen.getByLabelText('Önceki dönem').props.accessibilityState?.disabled).toBe(true);

    await press('Sonraki dönem');
    expect(await screen.findByText('01.12.2026 - 31.12.2026 (şimdiki dönem)')).toBeTruthy();
  });

  it('dönem listesi önceki dönemlerin bakiyesini yazıyla gösterir', async () => {
    await openLedger({ 'GET /api/ledger/households/h1/statement': () => json(200, statement([])) });
    await press('Tüm dönemleri göster');
    expect(await screen.findByText('01.11.2026 - 30.11.2026')).toBeTruthy();
    expect(screen.getByText('Borcunuz var')).toBeTruthy();
    expect(screen.getByText('150,00 ₺')).toBeTruthy();
  });

  it('hata: veri yokken "Tekrar dene" ile yeniden yükler', async () => {
    let fail = true;
    await openLedger(
      {
        'GET /api/ledger/households/h1/statement': () =>
          fail ? problem(404, 'not_found', 'Kayıt bulunamadı.') : json(200, statement([entry()])),
      },
      false,
    );
    expect(await screen.findByText('Kayıt bulunamadı.')).toBeTruthy();
    fail = false;
    await press('Tekrar dene');
    expect(await screen.findByText('Alacak: +250,00 ₺')).toBeTruthy();
  });
});

describe('Kaynak süzgeci (Tümü / Alışveriş / Avans / Süt)', () => {
  const STATEMENT = 'GET /api/ledger/households/h1/statement';

  it('Tümü süzgeç göndermez; seçilen kaynak `source` olarak gider, sonra Tümü geri döner', async () => {
    const api = await openLedger({ [STATEMENT]: () => json(200, statement([entry()])) });
    await screen.findByText('Alacak: +250,00 ₺');
    expect(api.of(STATEMENT)[0]!.query.get('source')).toBeNull();
    const sources = [
      ['Alışveriş kayıtları', 'Shop'],
      ['Avans kayıtları', 'Advance'],
      ['Süt kayıtları', 'Milk'],
    ] as const;
    for (const [label, value] of sources) {
      await press(label);
      await waitFor(() => expect(api.of(STATEMENT).at(-1)!.query.get('source')).toBe(value));
    }
    // Tümü: süzgeçsiz sorgu önbellekte (aynı anahtar); yeniden istek şart değil, ama süzgeç kalkmış olmalı.
    await press('Tüm kayıtlar');
    expect(await screen.findByText('Alacak: +250,00 ₺')).toBeTruthy();
    expect(await screen.findByLabelText('Tüm kayıtlar, seçili')).toBeTruthy();
    expect(screen.queryByText(/özet süzgeçten bağımsızdır/)).toBeNull();
  });

  it('süzgeç değişirken dönem başlığı ve özet kalır, ESKİ süzgecin satırları görünmez', async () => {
    let release: (r: Response) => void = () => {};
    let n = 0;
    await openLedger({
      [STATEMENT]: () =>
        ++n === 1
          ? json(200, statement([entry()]))
          : new Promise<Response>((res) => {
              release = res;
            }),
    });
    await screen.findByText('Alacak: +250,00 ₺');
    await press('Alışveriş kayıtları');
    // Yeni süzgecin sonucu gelmedi: başlık/özet durur, eski satır durmaz.
    expect(screen.getByText('Dönem özeti')).toBeTruthy();
    expect(screen.getByText('01.12.2026 - 31.12.2026 (şimdiki dönem)')).toBeTruthy();
    expect(screen.queryByText('Alacak: +250,00 ₺')).toBeNull();
    await act(async () => release(json(200, statement([entry({ id: 'e9' })]))));
    expect(await screen.findByText('Alacak: +250,00 ₺')).toBeTruthy();
  });

  it('süzgeçteyken dönem özeti dönemin TÜMÜ olduğunu söyler; süzgeçsizken bu not yoktur', async () => {
    await openLedger({ [STATEMENT]: () => json(200, statement([entry()])) });
    await screen.findByText('Alacak: +250,00 ₺');
    expect(screen.queryByText(/özet süzgeçten bağımsızdır/)).toBeNull();
    await press('Alışveriş kayıtları');
    expect(await screen.findByText(/özet süzgeçten bağımsızdır/)).toBeTruthy();
    expect(screen.getByText(/dönemin tüm kayıtlarının toplamıdır/)).toBeTruthy();
    expect(screen.getByText('Dönem özeti')).toBeTruthy();
  });

  it('süzgeçte boş liste metni kaynağa uygundur', async () => {
    await openLedger({
      [STATEMENT]: (req) =>
        json(200, req.query.get('source') ? statement([]) : statement([entry()])),
    });
    await screen.findByText('Alacak: +250,00 ₺');
    await press('Avans kayıtları');
    expect(await screen.findByText('Bu dönemde avans kaydı yok.')).toBeTruthy();
    await press('Alışveriş kayıtları');
    expect(await screen.findByText('Bu dönemde alışveriş kaydı yok.')).toBeTruthy();
    await press('Süt kayıtları');
    expect(await screen.findByText('Bu dönemde süt kaydı yok.')).toBeTruthy();
  });
});
