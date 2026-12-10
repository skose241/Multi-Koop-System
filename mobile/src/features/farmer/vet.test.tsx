import { screen } from '@testing-library/react-native';
import { json } from '../../test/fetchMock';
import { freezeDate, SCREEN_MARK, openFromHome, renderFarmerApp } from '../../test/farmerApp';
import { animal, balanceOverview, check, vetRecord } from '../../test/fixtures';
import { press } from '../../test/renderApp';

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => jest.useRealTimers());

const page = (items: unknown[]) => ({ items, page: 1, pageSize: 20, totalCount: items.length });

const routes = {
  'GET /api/ledger/households/h1/balance': () => json(200, balanceOverview()),
  'GET /api/vet/my/animals': () =>
    json(
      200,
      page([animal(), animal({ id: 'a2', earTag: 'TR0002', species: 'Sheep', status: 'Sold' })]),
    ),
  'GET /api/vet/my/upcoming-checks': () => json(200, [check()]),
  'GET /api/vet/my/records': () => json(200, page([vetRecord()])),
  'GET /api/vet/my/animals/a1': () =>
    json(200, {
      animal: animal(),
      records: [vetRecord()],
      previousHistory: [
        {
          performedAt: '2026-05-01T09:00:00+00:00',
          description: 'Önceki sahibin tedavisi',
          medicines: [{ name: 'Antibiyotik', quantity: 2, unit: 'Package' }],
        },
      ],
    }),
};

describe('Hayvanlar', () => {
  it('liste: küpe no, tür, durum; ücret notu; durum filtresi istek parametresi gönderir', async () => {
    const api = await renderFarmerApp(routes);
    await openFromHome(/^Hayvanlarım/, SCREEN_MARK.animals);
    expect(await screen.findByText(/TR0001/)).toBeTruthy();
    expect(screen.getByText(/TR0002/)).toBeTruthy();
    expect(
      screen.getByText('Veteriner ücreti süt kazancından kesilmez; veterinere elden ödenir.'),
    ).toBeTruthy();
    await press('Satıldı');
    await screen.findByText(/TR0001/);
    expect(api.of('GET /api/vet/my/animals').some((r) => r.query.get('status') === 'Sold')).toBe(
      true,
    );
  });

  it('boş liste: "Kayıtlı hayvanınız yok."', async () => {
    await renderFarmerApp({ ...routes, 'GET /api/vet/my/animals': () => json(200, page([])) });
    await openFromHome(/^Hayvanlarım/, SCREEN_MARK.animals);
    expect(await screen.findByText('Kayıtlı hayvanınız yok.')).toBeTruthy();
  });

  it('ayrıntı: işlem geçmişi, ödeme durumu, önceki sahiplik dönemi tutarsız (tutar/ödeme yok)', async () => {
    await renderFarmerApp(routes);
    await openFromHome(/^Hayvanlarım/, SCREEN_MARK.animals);
    await press(/Küpe no TR0001/);
    expect(await screen.findByText('Küpe no: TR0001')).toBeTruthy();
    expect(screen.getByText('Sarıkız')).toBeTruthy();
    expect(screen.getByText('Ödeme: Kısmen ödendi')).toBeTruthy();
    expect(screen.getByText('Aşı yapıldı')).toBeTruthy();
    expect(screen.getByText('Önceki sahibin tedavisi')).toBeTruthy();
    expect(screen.getByText('İlaçlar: Antibiyotik (2 paket)')).toBeTruthy();
    expect(screen.getAllByText('Önceki sahiplik dönemi').length).toBeGreaterThan(0);
  });

  it('yaklaşan kontroller ve işlemlerim sekmeleri', async () => {
    await renderFarmerApp(routes);
    await openFromHome(/^Hayvanlarım/, SCREEN_MARK.animals);
    await press('Yaklaşan kontroller');
    expect(await screen.findByText('20.12.2026')).toBeTruthy();
    await press('İşlemlerim');
    expect(await screen.findByText('Aşı yapıldı')).toBeTruthy();
  });

  it('veteriner izni yoksa sekme çıkmaz', async () => {
    await renderFarmerApp(routes, { permissions: ['Vet.Animals.View.Own'] });
    await openFromHome(/^Hayvanlarım/, SCREEN_MARK.animals);
    await screen.findByText(/TR0001/);
    expect(screen.queryByText('Yaklaşan kontroller')).toBeNull();
    expect(screen.queryByText('İşlemlerim')).toBeNull();
  });
});
