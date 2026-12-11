import { screen } from '@testing-library/react-native';
import { json, mockFetch, problem } from '../../test/fetchMock';
import {
  ALL_PERMS,
  SCREEN_MARK,
  freezeDate,
  renderFarmerApp,
  openFromHome,
} from '../../test/farmerApp';
import {
  animal,
  balanceOverview,
  check,
  milkDay,
  milkReport,
  notifications,
  notification,
  priceItem,
} from '../../test/fixtures';
import { press } from '../../test/renderApp';

const homeRoutes = {
  'GET /api/ledger/households/h1/balance': () => json(200, balanceOverview('3799.50')),
  'GET /api/milk/households/h1/report': () =>
    json(
      200,
      milkReport([
        milkDay({ date: '2026-12-10', morningKg: '12.5', eveningKg: null, totalKg: '12.5' }),
      ]),
    ),
  'GET /api/vet/my/upcoming-checks': () =>
    json(200, [
      check({ checkDate: '2026-12-20' }),
      check({ recordId: 'v2', checkDate: '2026-12-15' }),
    ]),
  'GET /api/vet/my/animals': () =>
    json(200, { items: [animal()], page: 1, pageSize: 1, totalCount: 3 }),
  'GET /api/notifications': () => json(200, notifications([notification()], 2, 5)),
  'GET /api/prices/items': () => json(200, [priceItem()]),
};

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => jest.useRealTimers());

describe('Ana sayfa', () => {
  it('izinli kartları gösterir: bakiye (yazıyla alacak), bugünkü süt, yaklaşan kontrol, hayvan, fiyat, bildirim', async () => {
    await renderFarmerApp(homeRoutes);

    expect(await screen.findByText('3.799,50 ₺')).toBeTruthy();
    expect(screen.getByText('Alacağınız var')).toBeTruthy();
    expect(screen.getByText('01.12.2026 - 31.12.2026')).toBeTruthy();
    // Bugünkü süt
    expect(await screen.findByText('12,5 kg')).toBeTruthy();
    expect(screen.getByText('Kayıt yok')).toBeTruthy(); // akşam
    // En yakın kontrol (15.12 < 20.12)
    expect(await screen.findByText('15.12.2026 · Aşı')).toBeTruthy();
    expect(screen.getByText('Toplam 2 yaklaşan kontrol')).toBeTruthy();
    expect(await screen.findByText('3 aktif hayvanınız var')).toBeTruthy();
    expect(await screen.findByText('Süt: 20,50 ₺ / kg')).toBeTruthy();
    expect(await screen.findByText('2 okunmamış bildirim')).toBeTruthy();
  });

  it('bugünkü süt isteği Türkiye gününe göre (gece yarısından sonra ertesi gün)', async () => {
    freezeDate('2026-12-10T21:30:00Z'); // Türkiye'de 11 Aralık 00:30
    const api = await renderFarmerApp(homeRoutes);
    await screen.findByText('Bu dönemki bakiye');
    const req = api.of('GET /api/milk/households/h1/report')[0]!;
    expect(req.query.get('from')).toBe('2026-12-11');
    expect(req.query.get('to')).toBe('2026-12-11');
  });

  it('borçta "Borcunuz var" yazar (yalnızca renk/işaret değil)', async () => {
    await renderFarmerApp({
      ...homeRoutes,
      'GET /api/ledger/households/h1/balance': () => json(200, balanceOverview('-420.00')),
    });
    expect(await screen.findByText('Borcunuz var')).toBeTruthy();
    expect(screen.getByText('420,00 ₺')).toBeTruthy();
    expect(screen.queryByText('Alacağınız var')).toBeNull();
  });

  it('bakiye sıfırsa "Bakiye yok"', async () => {
    await renderFarmerApp({
      ...homeRoutes,
      'GET /api/ledger/households/h1/balance': () => json(200, balanceOverview('0.00')),
    });
    expect(await screen.findByText('Bakiye yok')).toBeTruthy();
  });

  it('yaklaşan kontrol yoksa o kart hiç görünmez', async () => {
    await renderFarmerApp({
      ...homeRoutes,
      'GET /api/vet/my/upcoming-checks': () => json(200, []),
    });
    await screen.findByText('Bu dönemki bakiye');
    await screen.findByText('3 aktif hayvanınız var');
    expect(screen.queryByText('Yaklaşan veteriner kontrolü')).toBeNull();
  });

  it('bugün süt kaydı yoksa "Bugün için süt kaydı yok" (0 yazılmaz)', async () => {
    await renderFarmerApp({
      ...homeRoutes,
      'GET /api/milk/households/h1/report': () => json(200, milkReport([])),
    });
    expect(await screen.findByText('Bugün için süt kaydı yok.')).toBeTruthy();
    expect(screen.queryByText(/^0 kg$/)).toBeNull();
  });

  it('bir kart düşerse diğerleri görünür; düşen kartta "Tekrar dene" çalışır', async () => {
    let fail = true;
    const api = await renderFarmerApp({
      ...homeRoutes,
      'GET /api/ledger/households/h1/balance': () =>
        fail ? problem(500, 'server_error') : json(200, balanceOverview('3799.50')),
    });
    expect(await screen.findByText('2 okunmamış bildirim')).toBeTruthy();
    expect(await screen.findByText(/^Yüklenemedi/, undefined, { timeout: 8000 })).toBeTruthy();
    expect(screen.getByText('Süt: 20,50 ₺ / kg')).toBeTruthy();
    fail = false;
    await press('Tekrar dene');
    expect(await screen.findByText('3.799,50 ₺')).toBeTruthy();
    expect(api.count('GET /api/ledger/households/h1/balance')).toBeGreaterThan(1);
  }, 15000);

  it('kart yüklenirken ya da hata verdiğinde de tek dokunuşla ekranı açar', async () => {
    await renderFarmerApp({
      ...homeRoutes,
      'GET /api/ledger/households/h1/balance': () => new Promise<Response>(() => undefined),
    });
    await openFromHome(/^Bu dönemki bakiye. Yükleniyor/, SCREEN_MARK.ledger);
  });

  it('hata veren kart da ekranını açar', async () => {
    await renderFarmerApp({
      ...homeRoutes,
      'GET /api/ledger/households/h1/balance': () => problem(400, 'bad_request'),
    });
    await openFromHome(/^Bu dönemki bakiye. Yüklenemedi/, SCREEN_MARK.ledger);
  });

  it('ekran okuyucu etiketi bakiye tutarını ve yönünü söyler', async () => {
    await renderFarmerApp(homeRoutes);
    expect(
      await screen.findByLabelText(/^Bu dönemki bakiye.*Alacağınız var: 3\.799,50 ₺/),
    ).toBeTruthy();
  });

  it('izin yoksa o kartlar çıkmaz ve istek de atılmaz; fiyat ve bildirim herkese açık', async () => {
    const api = await renderFarmerApp(homeRoutes, { permissions: ['Milk.Record.View.Own'] });
    await screen.findByText('Bugünkü süt');
    expect(screen.queryByText('Bu dönemki bakiye')).toBeNull();
    expect(screen.queryByText('Hayvanlarım')).toBeNull();
    expect(api.count('GET /api/ledger/households/h1/balance')).toBe(0);
    expect(api.count('GET /api/vet/my/animals')).toBe(0);
    expect(api.count('GET /api/vet/my/upcoming-checks')).toBe(0);
    expect(await screen.findByText('Fiyatlar')).toBeTruthy();
    expect(await screen.findByText('Bildirimler')).toBeTruthy();
  });

  it('hanesi olmayan kullanıcı: kısa açıklama + fiyatlar ve bildirimler; hane istekleri yok', async () => {
    const api = await renderFarmerApp(homeRoutes, { permissions: ALL_PERMS, householdId: null });
    expect(await screen.findByText(/Hesabınıza bağlı bir hane yok/)).toBeTruthy();
    expect(await screen.findByText('Fiyatlar')).toBeTruthy();
    expect(await screen.findByText('Bildirimler')).toBeTruthy();
    expect(screen.queryByText('Bu dönemki bakiye')).toBeNull();
    expect(api.count('GET /api/ledger/households/h1/balance')).toBe(0);
    expect(api.count('GET /api/milk/households/h1/report')).toBe(0);
  });
});

// mockFetch içe aktarımı yalnızca tip için gerekir.
void mockFetch;
