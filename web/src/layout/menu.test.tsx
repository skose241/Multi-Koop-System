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
