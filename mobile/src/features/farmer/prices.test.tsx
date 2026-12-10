import { screen } from '@testing-library/react-native';
import { json } from '../../test/fetchMock';
import { freezeDate, SCREEN_MARK, openFromHome, renderFarmerApp } from '../../test/farmerApp';
import { priceItem } from '../../test/fixtures';
import { press } from '../../test/renderApp';

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => jest.useRealTimers());

const item = priceItem({
  nextPrice: '22',
  nextValidFrom: '2027-01-01T00:00:00+03:00',
});
const version = (id: string, validFrom: string, price: string, voidedAt: string | null = null) => ({
  id,
  validFrom,
  price,
  note: null,
  createdByName: null,
  voidedAt,
});

describe('Fiyatlar', () => {
  it('liste: güncel ve gelecek fiyat tarihiyle; geçmiş ekranı grafik + okunur liste, iptal edilen görünmez', async () => {
    await renderFarmerApp({
      'GET /api/prices/items': () =>
        json(200, [
          item,
          priceItem({ id: 'p2', name: 'Yem', currentPrice: null, currentValidFrom: null }),
        ]),
      'GET /api/prices/items/p1/history': () =>
        json(200, {
          item,
          versions: [
            version('v1', '2026-10-01T00:00:00+03:00', '19'),
            version('v2', '2026-11-01T00:00:00+03:00', '20.5'),
            version('v3', '2026-11-20T00:00:00+03:00', '99', '2026-11-19T00:00:00Z'),
            version('v4', '2027-01-01T00:00:00+03:00', '22'),
          ],
        }),
    });
    await openFromHome(/^Fiyatlar/, SCREEN_MARK.prices);
    expect(await screen.findByText('20,50 ₺ / kg')).toBeTruthy();
    expect(
      screen.getByText('Gelecek fiyat: 22,00 ₺ / kg (01.01.2027 tarihinden itibaren)'),
    ).toBeTruthy();
    expect(screen.getByText('Güncel fiyat girilmemiş.')).toBeTruthy();

    await press(
      'Süt. Güncel fiyat 20,50 ₺ / kg, 01.11.2026 tarihinden beri. Gelecek fiyat 22,00 ₺ / kg, 01.01.2027 tarihinden itibaren. Fiyat geçmişi için dokunun',
    );
    expect(await screen.findByText('Fiyat listesi')).toBeTruthy();
    expect(screen.getByText('Fiyat grafiği (₺ / kg)')).toBeTruthy();
    expect(screen.getByText('20,50 ₺ / kg')).toBeTruthy();
    expect(screen.getByText('22,00 ₺ / kg')).toBeTruthy();
    expect(screen.getByText('19,00 ₺ / kg')).toBeTruthy();
    expect(screen.queryByText('99,00 ₺ / kg')).toBeNull();
    expect(screen.getByText('01.01.2027 tarihinden itibaren (gelecek)')).toBeTruthy();
  });

  it('boş liste', async () => {
    await renderFarmerApp({ 'GET /api/prices/items': () => json(200, []) });
    await openFromHome(/^Fiyatlar/, SCREEN_MARK.prices);
    expect(await screen.findByText('Fiyat kalemi yok.')).toBeTruthy();
  });
});
