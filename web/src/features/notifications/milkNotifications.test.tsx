import { screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';

const T = { timeout: 10000 };

describe('Süt bildirimleri', () => {
  it('süt kaydı ve düzeltme bildirimleri etiketle ve Sütüm bağlantısıyla listelenir', async () => {
    loginAs(['Milk.Record.View.Own']);
    server.use(
      http.get(`${API_URL}/api/notifications`, () =>
        HttpResponse.json({
          items: [
            {
              id: 'n-1',
              type: 'milk.recorded',
              title: 'Süt kaydı',
              body: 'Bugün sabah 23,5 kg süt kaydedildi.',
              createdAt: '2026-12-09T05:00:00Z',
              isRead: false,
            },
            {
              id: 'n-2',
              type: 'milk.corrected',
              title: 'Süt kaydı düzeltildi',
              body: 'Süt kaydı düzeltildi: 23,5 → 24,0 kg.',
              createdAt: '2026-12-09T06:00:00Z',
              isRead: true,
            },
          ],
          page: 1,
          pageSize: 20,
          totalCount: 2,
          unreadCount: 1,
        }),
      ),
    );
    renderApp('/bildirimler');
    expect(
      await screen.findByText('Bugün sabah 23,5 kg süt kaydedildi.', {}, T),
    ).toBeInTheDocument();
    expect(screen.getByText('Süt düzeltmesi', { selector: '.ant-tag' })).toBeInTheDocument();
    expect(screen.getByText('Süt kaydı', { selector: '.ant-tag' })).toBeInTheDocument();
    const links = screen.getAllByRole('link', { name: 'Sütüm sayfasına git' });
    expect(links).toHaveLength(2);
    expect(links[0]).toHaveAttribute('href', '/sutum');
  });

  it('Milk.Record.View.Own izni yoksa Sütüm bağlantısı gösterilmez', async () => {
    loginAs([]);
    server.use(
      http.get(`${API_URL}/api/notifications`, () =>
        HttpResponse.json({
          items: [
            {
              id: 'n-1',
              type: 'milk.recorded',
              title: 'Süt kaydı',
              body: 'Bugün sabah 23,5 kg süt kaydedildi.',
              createdAt: '2026-12-09T05:00:00Z',
              isRead: false,
            },
          ],
          page: 1,
          pageSize: 20,
          totalCount: 1,
          unreadCount: 1,
        }),
      ),
    );
    renderApp('/bildirimler');
    expect(
      await screen.findByText('Bugün sabah 23,5 kg süt kaydedildi.', {}, T),
    ).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Sütüm sayfasına git' })).not.toBeInTheDocument();
  });
});
