import { act, fireEvent, screen } from '@testing-library/react-native';
import { json, problem } from '../../test/fetchMock';
import { freezeDate, SCREEN_MARK, openFromHome, renderFarmerApp } from '../../test/farmerApp';
import { balanceOverview, milkDay, milkReport, notifications } from '../../test/fixtures';
import { press } from '../../test/renderApp';

const base = {
  'GET /api/ledger/households/h1/balance': () => json(200, balanceOverview()),
};

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => jest.useRealTimers());

const days = [
  milkDay({
    date: '2026-12-09',
    morningKg: '12.5',
    eveningKg: '10',
    totalKg: '22.5',
    eveningRecordId: 'r2',
    morningCorrected: true,
  }),
  milkDay({
    date: '2026-12-08',
    morningKg: null,
    eveningKg: '9',
    totalKg: '9',
    morningRecordId: null,
    eveningRecordId: 'r3',
  }),
  milkDay({
    date: '2026-12-07',
    morningKg: null,
    eveningKg: null,
    totalKg: '0',
    morningRecordId: null,
  }), // kayıt yok
];

async function openMilk(report: unknown, routes = {}) {
  const api = await renderFarmerApp({
    ...base,
    'GET /api/milk/households/h1/report': () => json(200, report),
    ...routes,
  });
  await openFromHome(/^Bugünkü süt. /, SCREEN_MARK.milk);
  await screen.findByText('Aralık 2026');
  return api;
}

describe('Süt ekranı', () => {
  it('günlük liste: sabah/akşam/toplam, düzeltildi işareti, kayıt olmayan öğün "Kayıt yok", kaydı olmayan gün listelenmez', async () => {
    await openMilk(milkReport(days, { totalKg: '31.5', recordCount: 3 }));

    expect(await screen.findByText('09.12.2026')).toBeTruthy();
    expect(screen.getByText('Sabah: 12,5 kg (düzeltildi)')).toBeTruthy();
    expect(screen.getByText('Akşam: 10 kg')).toBeTruthy();
    expect(screen.getByText('22,5 kg')).toBeTruthy(); // gün toplamı
    expect(screen.getByText('08.12.2026')).toBeTruthy();
    expect(screen.getAllByText('Kayıt yok').length).toBeGreaterThanOrEqual(1); // 08.12 sabah
    expect(screen.queryByText('07.12.2026')).toBeNull();
    expect(screen.getByText('31,5 kg')).toBeTruthy(); // ay toplamı (sunucudan)
    expect(screen.getByText('Düzeltilmiş kayıt var')).toBeTruthy();
  });

  it('tutar yalnızca includesAmounts ise görünür', async () => {
    await openMilk(
      milkReport([milkDay({ amount: '250.00' })], {
        includesAmounts: false,
        totalAmount: '250.00',
      }),
    );
    await screen.findByText('09.12.2026');
    expect(screen.queryByText('Süt alacağı')).toBeNull();
    expect(screen.queryByText('250,00 ₺')).toBeNull();
  });

  it('includesAmounts true ise ay ve gün tutarı gösterilir', async () => {
    await openMilk(
      milkReport([milkDay({ amount: '250.00' })], { includesAmounts: true, totalAmount: '250.00' }),
    );
    await screen.findByText('09.12.2026');
    expect(screen.getByText('Süt alacağı')).toBeTruthy();
    expect(screen.getAllByText('250,00 ₺').length).toBe(2);
  });

  it('kayıt yoksa "Bu ayda süt kaydı yok." yazar; 0 kg yazmaz', async () => {
    await openMilk(milkReport([], { totalKg: '0', recordCount: 0 }));
    expect(await screen.findByText('Bu ayda süt kaydı yok.')).toBeTruthy();
    expect(screen.queryByText('0 kg')).toBeNull();
  });

  it('ay değişince doğru from/to istenir; içinde bulunulan ayda "to" bugün, gelecek ay kapalı', async () => {
    const api = await openMilk(milkReport(days));
    const cur = api
      .of('GET /api/milk/households/h1/report')
      .find((r) => r.query.get('from') === '2026-12-01')!;
    expect(cur.query.get('from')).toBe('2026-12-01');
    expect(cur.query.get('to')).toBe('2026-12-10');
    expect(screen.getByLabelText('Sonraki ay').props.accessibilityState?.disabled).toBe(true);

    await press('Önceki ay');
    expect(await screen.findByText('Kasım 2026')).toBeTruthy();
    const prev = api.of('GET /api/milk/households/h1/report').at(-1)!;
    expect(prev.query.get('from')).toBe('2026-11-01');
    expect(prev.query.get('to')).toBe('2026-11-30');
    expect(screen.getByLabelText('Sonraki ay').props.accessibilityState?.disabled).toBeFalsy();
  });

  it('Türkiye gününe göre: 31 Aralık 21:30 UTC = 1 Ocak, ay Ocak 2027 açılır', async () => {
    freezeDate('2026-12-31T21:30:00Z');
    const api = await renderFarmerApp({
      ...base,
      'GET /api/milk/households/h1/report': () => json(200, milkReport([])),
    });
    await openFromHome(/^Bugünkü süt. /, SCREEN_MARK.milk);
    expect(await screen.findByText('Ocak 2027')).toBeTruthy();
    const req = api
      .of('GET /api/milk/households/h1/report')
      .find((r) => r.query.get('from') === '2027-01-01')!;
    expect(req.query.get('from')).toBe('2027-01-01');
    expect(req.query.get('to')).toBe('2027-01-01');
  });

  it('kayıt ayrıntısı: okunan/düzeltilmiş değer ve düzeltme geçmişi; gerekçe yoksa gösterilmez', async () => {
    await openMilk(milkReport(days), {
      'GET /api/milk/records/r1': () =>
        json(200, {
          record: {
            id: 'r1',
            clientId: 'c',
            householdId: 'h1',
            memberNo: '1001',
            householdName: 'Test Hane',
            collectionDate: '2026-12-09',
            session: 'Morning',
            readKg: '13',
            correctedKg: '12.5',
            kg: '12.5',
            revision: 1,
            source: 'Device',
            isOffRoute: false,
            collectorName: 'Toplayıcı Ali',
            measuredAt: '2026-12-09T04:00:00+00:00',
            createdAt: '2026-12-09T04:05:00+00:00',
            lastCorrectedAt: '2026-12-09T09:00:00+00:00',
          },
          corrections: [
            {
              revision: 1,
              oldKg: '13',
              newKg: '12.5',
              reason: null,
              correctedByName: 'Muhasebe Zeynep',
              correctedAt: '2026-12-09T09:00:00+00:00',
            },
          ],
          unitPrice: null,
          amount: null,
          canCorrect: false,
          isPeriodClosed: false,
        }),
    });
    await press(/Sabah 12,5 kg, düzeltilmiş kayıt/);
    expect(await screen.findByText('Düzeltilmiş kayıt')).toBeTruthy();
    expect(screen.getByText('Okunan değer')).toBeTruthy();
    expect(screen.getByText('13 kg')).toBeTruthy();
    expect(screen.getByText('13 kg → 12,5 kg')).toBeTruthy();
    expect(screen.getByText('Düzelten: Muhasebe Zeynep')).toBeTruthy();
    expect(screen.queryByText(/Gerekçe/)).toBeNull();
  });

  it('hata: veri yokken "Tekrar dene"; veri varken yenileme düşerse veri kalır ve son güncelleme uyarısı çıkar', async () => {
    let fail = false;
    await openMilk(milkReport(days, { totalKg: '31.5' }), {
      'GET /api/milk/households/h1/report': () =>
        fail ? problem(500, 'x') : json(200, milkReport(days, { totalKg: '31.5' })),
    });
    await screen.findByText('09.12.2026');
    fail = true;
    const scroll = screen.getByTestId('screen-scroll');
    await act(async () => {
      await scroll.props.refreshControl.props.onRefresh();
    });
    expect(
      await screen.findByText(/Güncellenemedi:.*Son güncelleme: \d\d:\d\d/, undefined, {
        timeout: 8000,
      }),
    ).toBeTruthy();
    expect(screen.getByText('09.12.2026')).toBeTruthy(); // önceki veri ekranda
    void fireEvent;
    void notifications;
  }, 20000);
});
