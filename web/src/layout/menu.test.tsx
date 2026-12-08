import { screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../test/renderApp';
import { API_URL, server } from '../test/server';
import { loginAs } from '../test/session';

const T = { timeout: 10000 };

beforeEach(() =>
  server.use(
    http.get(`${API_URL}/api/health`, () =>
      HttpResponse.json({ status: 'ok', version: '1', database: 'ok' }),
    ),
  ),
);

describe('İzne göre menü ve sayfalar', () => {
  it('izni olmayan menü öğelerini göstermez', async () => {
    loginAs(['Households.View.Own']);
    renderApp('/');
    expect(await screen.findByRole('link', { name: 'Haneler / Üyeler' }, T)).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Excel Üye Aktarma' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Kullanıcılar' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Roller ve İzinler' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'İşlem Kayıtları' })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Bildirimler' })).toBeInTheDocument();
  });

  it('muhasebe izinleri hane yazma ve içe aktarma menüsünü açar', async () => {
    loginAs(['Households.View', 'Households.Manage', 'Households.Import']);
    renderApp('/');
    expect(await screen.findByRole('link', { name: 'Excel Üye Aktarma' }, T)).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Kullanıcılar' })).not.toBeInTheDocument();
  });

  it('yönetim kurulu mali izinleri: kullanıcılar, roller ve işlem kayıtları görünür', async () => {
    loginAs(['Users.FinancialRoles.Manage', 'Roles.FinancialPermissions.Manage', 'Audit.View']);
    renderApp('/');
    expect(await screen.findByRole('link', { name: 'Kullanıcılar' }, T)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Roller ve İzinler' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'İşlem Kayıtları' })).toBeInTheDocument();
  });

  it('izni olmayan sayfaya doğrudan gidilirse erişim yok ekranı gösterilir', async () => {
    loginAs([]);
    renderApp('/kullanicilar');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });
});

describe('Faz 2 mali menü öğeleri', () => {
  const FINANCE = [
    'Cari Hesabım',
    'Cari Hesap Bakiyeleri',
    'Açılış Bakiyesi Aktarma',
    'Dönemler ve Hakediş',
    'Ödeme Kaydı',
  ];

  it('sistem sahibi mali ekranları görmez; fiyatlar herkese açıktır', async () => {
    loginAs(['Users.Manage', 'Roles.Manage', 'Audit.View.Technical']);
    renderApp('/');
    expect(await screen.findByRole('link', { name: 'Kullanıcılar' }, T)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Fiyatlar' })).toBeInTheDocument();
    for (const label of FINANCE) {
      expect(screen.queryByRole('link', { name: label })).not.toBeInTheDocument();
    }
  });

  it('muhasebe: bakiyeler, açılış aktarma, dönemler ve ödeme görünür', async () => {
    loginAs([
      'Ledger.View',
      'Ledger.OpeningBalance.Import',
      'Settlement.Prepare',
      'Settlement.Payout.Record',
      'Prices.Manage',
    ]);
    renderApp('/');
    expect(
      await screen.findByRole('link', { name: 'Cari Hesap Bakiyeleri' }, T),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Açılış Bakiyesi Aktarma' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Dönemler ve Hakediş' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Ödeme Kaydı' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Cari Hesabım' })).not.toBeInTheDocument();
  });

  it('yönetim kurulu: yalnızca onay izniyle dönemler görünür, ödeme/açılış görünmez', async () => {
    loginAs(['Ledger.View', 'Settlement.Approve', 'Settlement.PeriodSettings.Manage']);
    renderApp('/');
    expect(await screen.findByRole('link', { name: 'Dönemler ve Hakediş' }, T)).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Ödeme Kaydı' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Açılış Bakiyesi Aktarma' })).not.toBeInTheDocument();
  });

  it('çiftçi (yalnızca kendi hanesi): "Cari Hesabım" görünür, diğer mali ekranlar görünmez', async () => {
    loginAs(['Ledger.View.Own', 'Households.View.Own']);
    renderApp('/');
    expect(await screen.findByRole('link', { name: 'Cari Hesabım' }, T)).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Cari Hesap Bakiyeleri' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Dönemler ve Hakediş' })).not.toBeInTheDocument();
  });
});

describe('Bildirim simgesi', () => {
  it('okunmamış sayısını rozet olarak gösterir', async () => {
    loginAs([]);
    server.use(
      http.get(`${API_URL}/api/notifications`, () =>
        HttpResponse.json({
          items: [
            {
              id: 'n1',
              type: 't',
              title: 'Talep onaylandı',
              body: 'x',
              createdAt: '2026-12-01T10:00:00Z',
              isRead: false,
            },
          ],
          page: 1,
          pageSize: 5,
          totalCount: 1,
          unreadCount: 3,
        }),
      ),
    );
    renderApp('/');
    expect(await screen.findByText('3', {}, T)).toBeInTheDocument();
  });
});

describe('Fiyat bildirimleri', () => {
  it('prices.changed ve prices.change_voided türleri etiket ve fiyat sayfası bağlantısıyla görünür', async () => {
    loginAs([]);
    const n = (id: string, type: string, title: string) => ({
      id,
      type,
      title,
      body: 'Süt fiyatı 20,00 TL/kg.',
      createdAt: '2026-12-01T10:00:00Z',
      isRead: false,
    });
    server.use(
      http.get(`${API_URL}/api/notifications`, () =>
        HttpResponse.json({
          items: [
            n('1', 'prices.changed', 'Fiyat güncellendi'),
            n('2', 'prices.change_voided', 'Fiyat değişikliği iptal edildi'),
          ],
          page: 1,
          pageSize: 20,
          totalCount: 2,
          unreadCount: 2,
        }),
      ),
    );
    renderApp('/bildirimler');
    expect(
      await screen.findByText('Fiyat güncellendi', { selector: 'strong' }, T),
    ).toBeInTheDocument();
    expect(
      screen.getByText('Fiyat değişikliği iptal edildi', { selector: 'strong' }),
    ).toBeInTheDocument();
    expect(screen.getByText('Fiyat iptali')).toBeInTheDocument();
    expect(screen.getAllByRole('link', { name: 'Fiyatlara git' })).toHaveLength(2);
  });
});
