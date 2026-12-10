import { screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';
import { FARMER_PERMS, T, VET_PERMS, household } from './testData';

const VET_LINKS = [
  'İşlemlerim',
  'Yeni işlem',
  'Ödeme al',
  'Müşteriler',
  'Hayvanlar',
  'Fiyat listem',
  'Gelir takibi',
  'Yaklaşan kontroller',
];

beforeEach(() =>
  server.use(
    http.get(`${API_URL}/api/health`, () =>
      HttpResponse.json({ status: 'ok', version: '1', database: 'ok' }),
    ),
  ),
);

async function links(permissions: string[]) {
  loginAs(permissions);
  renderApp('/');
  await screen.findByRole('link', { name: 'Sistem Durumu' }, T);
  return [...VET_LINKS, 'Hayvanlarım'].filter(
    (l) => screen.queryByRole('link', { name: l }) !== null,
  );
}

describe('Veteriner menüsü izne göre', () => {
  it('veteriner: tüm veteriner bağlantıları ve "Veteriner" grubu', async () => {
    const visible = await links(VET_PERMS);
    expect(visible).toEqual(VET_LINKS);
    expect(
      screen.getByText('Veteriner', { selector: '.ant-menu-submenu-title *' }),
    ).toBeInTheDocument();
  });

  it('çiftçi: yalnızca "Hayvanlarım"; Veteriner grubu yok', async () => {
    expect(await links(FARMER_PERMS)).toEqual(['Hayvanlarım']);
    expect(screen.queryByText('Veteriner', { selector: '.ant-menu-submenu-title *' })).toBeNull();
  });

  it('yönetim kurulu / muhasebe (veteriner izni yok): hiçbir veteriner bağlantısı görünmez', async () => {
    expect(
      await links(['Ledger.View', 'Households.View', 'Settlement.Approve', 'Reports.View']),
    ).toEqual([]);
  });

  it('yalnızca fiyat izni olan: yalnızca "Fiyat listem"', async () => {
    expect(await links(['Vet.Prices.Manage'])).toEqual(['Fiyat listem']);
  });
});

describe('Veteriner sayfa koruması', () => {
  it.each([
    '/veteriner/islemler',
    '/veteriner/islemler/yeni',
    '/veteriner/odemeler',
    '/veteriner/musteriler',
    '/veteriner/hayvanlar',
    '/veteriner/fiyatlar',
    '/veteriner/gelir',
    '/veteriner/kontroller',
  ])('izni olmayan %s sayfasına erişemez', async (path) => {
    loginAs(FARMER_PERMS);
    renderApp(path);
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });

  it('izinsiz kullanıcı /hayvanlarim sayfasına erişemez', async () => {
    loginAs(['Ledger.View']);
    renderApp('/hayvanlarim');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });
});

describe('Hane detayında veteriner sekmesi yok', () => {
  it('tüm izinlere sahip olsa da yalnızca cari hesap ve süt sekmeleri vardır', async () => {
    loginAs([...VET_PERMS, 'Households.View', 'Ledger.View', 'Milk.Record.View']);
    server.use(
      http.get(`${API_URL}/api/households/h-1`, () =>
        HttpResponse.json({
          household: {
            ...household,
            notificationChannel: 'App',
            responsible: {
              personId: 'p',
              fullName: 'Ali Yılmaz',
              maskedNationalId: '100******46',
              phone: '+905550000000',
            },
          },
          responsibleHistory: [],
        }),
      ),
    );
    renderApp('/haneler/h-1');
    expect(await screen.findByRole('tab', { name: 'Cari hesap' }, T)).toBeInTheDocument();
    expect(screen.queryByRole('tab', { name: /Veteriner/ })).toBeNull();
  });
});
