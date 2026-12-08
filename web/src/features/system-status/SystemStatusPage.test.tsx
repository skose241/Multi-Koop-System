import { screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';

describe('Sistem Durumu sayfası', () => {
  beforeEach(() => loginAs([]));

  it('başarılı yanıtta API ve veritabanı durumunu gösterir', async () => {
    server.use(
      http.get(`${API_URL}/api/health`, () =>
        HttpResponse.json({ status: 'ok', version: '1.2.3', database: 'ok' }),
      ),
    );
    renderApp('/');
    expect(await screen.findByText('Çalışıyor', {}, { timeout: 10000 })).toBeInTheDocument();
    expect(screen.getByText('Bağlı')).toBeInTheDocument();
    expect(screen.getByText('1.2.3')).toBeInTheDocument();
  });

  it('veritabanı kapalıysa uyarı gösterir', async () => {
    server.use(
      http.get(`${API_URL}/api/health`, () =>
        HttpResponse.json({ status: 'ok', version: '1.0.0', database: 'unavailable' }),
      ),
    );
    renderApp('/');
    expect(
      await screen.findByText('Veritabanına erişilemiyor', {}, { timeout: 10000 }),
    ).toBeInTheDocument();
    expect(screen.getByText('Erişilemiyor')).toBeInTheDocument();
  });

  it('sunucu hatasında anlaşılır Türkçe mesaj gösterir', async () => {
    server.use(
      http.get(`${API_URL}/api/health`, () =>
        HttpResponse.json({ title: 'Hata', status: 500, code: 'internal' }, { status: 500 }),
      ),
    );
    renderApp('/');
    expect(
      await screen.findByText('Sistem durumu alınamadı', {}, { timeout: 10000 }),
    ).toBeInTheDocument();
    expect(screen.getByText(/Sunucu bir hata ile karşılaştı/)).toBeInTheDocument();
  });

  it('ağ hatasında ulaşılamadı mesajı gösterir', async () => {
    server.use(http.get(`${API_URL}/api/health`, () => HttpResponse.error()));
    renderApp('/');
    expect(
      await screen.findByText(/Sunucuya ulaşılamadı/, {}, { timeout: 10000 }),
    ).toBeInTheDocument();
  });

  it('bilinmeyen adreste 404 sayfası gösterir', async () => {
    renderApp('/yok');
    expect(await screen.findByText('Sayfa bulunamadı', {}, { timeout: 10000 })).toBeInTheDocument();
  });
});
