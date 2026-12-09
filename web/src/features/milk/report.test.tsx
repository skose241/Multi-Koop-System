import { screen, waitFor } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';

const T = { timeout: 10000 };

const report = (extra: Record<string, unknown> = {}) => ({
  household: { id: 'h-own', memberNo: '1001', displayName: 'Yılmaz Hanesi' },
  from: '2026-11-09',
  to: '2026-12-09',
  days: [
    {
      date: '2026-12-08',
      morningKg: '20.000',
      eveningKg: '18.500',
      totalKg: '38.500',
      morningRecordId: 'r-1',
      eveningRecordId: 'r-2',
      morningCorrected: true,
      eveningCorrected: false,
      amount: null,
    },
  ],
  recordCount: 2,
  totalKg: '38.500',
  totalAmount: null,
  includesAmounts: false,
  ...extra,
});

describe('Hane süt raporu', () => {
  it('Sütüm: kendi hanesinin raporunu gösterir; tutar yoksa tutar sütunu yok', async () => {
    loginAs(['Milk.Record.View.Own']);
    let url: URL | null = null;
    server.use(
      http.get(`${API_URL}/api/milk/households/h-own/report`, ({ request }) => {
        url = new URL(request.url);
        return HttpResponse.json(report());
      }),
    );
    renderApp('/sutum');
    expect(await screen.findByText('Toplam süt', {}, T)).toBeInTheDocument();
    expect(screen.getAllByText('38,5 kg').length).toBeGreaterThan(0);
    expect(screen.getByText('20 kg')).toBeInTheDocument();
    expect(screen.getByText('Düzeltildi')).toBeInTheDocument();
    expect(screen.queryByText('Süt alacağı')).not.toBeInTheDocument();
    expect(screen.queryByRole('columnheader', { name: 'Tutar' })).not.toBeInTheDocument();
    expect(url!.searchParams.get('from')).toMatch(/^\d{4}-\d{2}-\d{2}$/);
    expect(url!.searchParams.get('to')).toMatch(/^\d{4}-\d{2}-\d{2}$/);
  });

  it('sunucu tutar gönderiyorsa tutarı gösterir', async () => {
    loginAs(['Milk.Record.View.Own', 'Ledger.View.Own']);
    server.use(
      http.get(`${API_URL}/api/milk/households/h-own/report`, () =>
        HttpResponse.json(
          report({
            includesAmounts: true,
            totalAmount: '596.75',
            days: [{ ...report().days[0], amount: '596.75' }],
          }),
        ),
      ),
    );
    renderApp('/sutum');
    expect(await screen.findByText('Süt alacağı', {}, T)).toBeInTheDocument();
    expect(screen.getAllByText('596,75 TL').length).toBe(2);
    expect(screen.getByRole('columnheader', { name: 'Tutar' })).toBeInTheDocument();
  });

  it('hane detayında Süt sekmesi; başka haneye erişimde 404 uyarısı', async () => {
    loginAs(['Milk.Record.View', 'Households.View']);
    server.use(
      http.get(`${API_URL}/api/households/h-9`, () =>
        HttpResponse.json({
          household: {
            id: 'h-9',
            memberNo: '1009',
            displayName: 'Başka Hane',
            status: 'Active',
            notificationChannel: 'App',
            responsible: null,
          },
          responsibleHistory: null,
        }),
      ),
      http.get(`${API_URL}/api/milk/households/h-9/report`, () => problem(404, 'not_found')),
    );
    renderApp('/haneler/h-9');
    const tab = await screen.findByRole('tab', { name: 'Süt' }, T);
    tab.click();
    expect(
      await screen.findByText('Hane bulunamadı ya da erişim yetkiniz yok', {}, T),
    ).toBeInTheDocument();
  });

  it('Sütüm sayfasında sunucu 404 verirse (başka hane) uyarı gösterir', async () => {
    loginAs(['Milk.Record.View.Own']);
    server.use(
      http.get(`${API_URL}/api/milk/households/h-own/report`, () => problem(404, 'not_found')),
    );
    renderApp('/sutum');
    expect(
      await screen.findByText('Hane bulunamadı ya da erişim yetkiniz yok', {}, T),
    ).toBeInTheDocument();
  });

  it('izni olmayan Sütüm sayfasına erişemez; hanesiz hesap bilgi mesajı alır', async () => {
    loginAs([]);
    renderApp('/sutum');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });

  it('hanesi olmayan kullanıcı için bilgi mesajı', async () => {
    loginAs(['Milk.Record.View.Own'], { householdId: null });
    renderApp('/sutum');
    await waitFor(
      () => expect(screen.getByText('Hesabınıza bağlı bir hane bulunmuyor.')).toBeInTheDocument(),
      T,
    );
  });
});
