import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';

const T = { timeout: 10000 };

const record = (extra: Record<string, unknown> = {}) => ({
  id: 'r-1',
  clientId: 'c-1',
  householdId: 'h-1',
  memberNo: '1001',
  householdName: 'Yılmaz Hanesi',
  collectionDate: '2026-12-09',
  session: 'Morning',
  readKg: '23.500',
  correctedKg: null,
  kg: '23.500',
  revision: 0,
  source: 'Device',
  isOffRoute: true,
  collectorName: 'Mehmet Toplayıcı',
  measuredAt: '2026-12-09T04:30:00Z',
  createdAt: '2026-12-09T04:31:00Z',
  lastCorrectedAt: null,
  ...extra,
});

const detail = (extra: Record<string, unknown> = {}) => ({
  record: record(),
  corrections: [],
  unitPrice: null,
  amount: null,
  canCorrect: true,
  isPeriodClosed: false,
  ...extra,
});

const COLLECTOR = ['Milk.Record.CorrectOwn', 'Milk.Record.View'];

describe('Süt kaydı ayrıntısı ve düzeltme', () => {
  it('okunan değer, kaynak, giren kişi ve güzergah dışı bilgisini gösterir; tutar yoksa tutar satırı yok', async () => {
    loginAs(COLLECTOR);
    server.use(http.get(`${API_URL}/api/milk/records/r-1`, () => HttpResponse.json(detail())));
    renderApp('/sut/kayitlar/r-1');
    expect(await screen.findByText('Yılmaz Hanesi (Üye no: 1001)', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Cihaz')).toBeInTheDocument();
    expect(screen.getByText('Mehmet Toplayıcı')).toBeInTheDocument();
    expect(screen.getByText('Güzergah dışı')).toBeInTheDocument();
    expect(screen.queryByText('Birim fiyat')).not.toBeInTheDocument();
    expect(screen.queryByText('Tutar')).not.toBeInTheDocument();
    expect(screen.getByText('Bu kayıt düzeltilmemiş')).toBeInTheDocument();
  });

  it('düzeltme geçmişini (eski → yeni, kim, gerekçe) ve mali kullanıcıya tutarı gösterir', async () => {
    loginAs([...COLLECTOR, 'Ledger.View']);
    server.use(
      http.get(`${API_URL}/api/milk/records/r-1`, () =>
        HttpResponse.json(
          detail({
            record: record({ correctedKg: '24.000', kg: '24.000', revision: 1 }),
            corrections: [
              {
                revision: 1,
                oldKg: '23.500',
                newKg: '24.000',
                reason: 'Tartı hatası',
                correctedByName: 'Ayşe Muhasebe',
                correctedAt: '2026-12-09T08:00:00Z',
              },
            ],
            unitPrice: '15.5000',
            amount: '372.00',
          }),
        ),
      ),
    );
    renderApp('/sut/kayitlar/r-1');
    expect(await screen.findByText('23,5 → 24 kg', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Ayşe Muhasebe')).toBeInTheDocument();
    expect(screen.getByText('Tartı hatası')).toBeInTheDocument();
    expect(screen.getByText('372,00 TL')).toBeInTheDocument();
    expect(screen.getByText('15,50 TL')).toBeInTheDocument();
  });

  it('gerekçe sunucudan null gelirse (çiftçi) gerekçe sütunu gösterilmez', async () => {
    loginAs(['Milk.Record.View.Own']);
    server.use(
      http.get(`${API_URL}/api/milk/records/r-1`, () =>
        HttpResponse.json(
          detail({
            canCorrect: false,
            corrections: [
              {
                revision: 1,
                oldKg: '23.500',
                newKg: '24.000',
                reason: null,
                correctedByName: 'Ayşe Muhasebe',
                correctedAt: '2026-12-09T08:00:00Z',
              },
            ],
          }),
        ),
      ),
    );
    renderApp('/sut/kayitlar/r-1');
    expect(await screen.findByText('23,5 → 24 kg', {}, T)).toBeInTheDocument();
    expect(screen.queryByRole('columnheader', { name: 'Gerekçe' })).not.toBeInTheDocument();
  });

  it('canCorrect false ise "Düzelt" düğmesi görünmez', async () => {
    loginAs(COLLECTOR);
    server.use(
      http.get(`${API_URL}/api/milk/records/r-1`, () =>
        HttpResponse.json(detail({ canCorrect: false })),
      ),
    );
    renderApp('/sut/kayitlar/r-1');
    expect(await screen.findByText('Yılmaz Hanesi (Üye no: 1001)', {}, T)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Düzelt' })).not.toBeInTheDocument();
  });

  it('canCorrect true ise gerekçe zorunlu; geçerli düzeltme gönderilir', async () => {
    loginAs(COLLECTOR);
    const bodies: Record<string, unknown>[] = [];
    let corrected = false;
    server.use(
      http.get(`${API_URL}/api/milk/records/r-1`, () =>
        HttpResponse.json(
          corrected
            ? detail({ record: record({ correctedKg: '24.250', kg: '24.250', revision: 1 }) })
            : detail(),
        ),
      ),
      http.post(`${API_URL}/api/milk/records/r-1/correct`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        corrected = true;
        return HttpResponse.json(record({ correctedKg: '24.250', kg: '24.250', revision: 1 }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/kayitlar/r-1');
    await user.click(await screen.findByRole('button', { name: 'Düzelt' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Yeni miktar (kg)'), '24,25');
    await user.click(within(dialog).getByRole('button', { name: /Düzeltmeyi kaydet/ }));
    expect(await within(dialog).findByText('Gerekçe zorunludur.', {}, T)).toBeInTheDocument();
    expect(bodies).toHaveLength(0);

    await user.type(within(dialog).getByLabelText('Gerekçe'), '  Tartı hatası  ');
    await user.click(within(dialog).getByRole('button', { name: /Düzeltmeyi kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toEqual({ newKg: '24.25', reason: 'Tartı hatası' });
    // Kayıt yenilenir: geçerli miktar düzeltilmiş değer olur.
    expect(await screen.findByText('Düzeltildi', {}, T)).toBeInTheDocument();
  });

  it('sunucu hatasını (dönem kapalı) pencerede Türkçe gösterir', async () => {
    loginAs(COLLECTOR);
    server.use(
      http.get(`${API_URL}/api/milk/records/r-1`, () => HttpResponse.json(detail())),
      http.post(`${API_URL}/api/milk/records/r-1/correct`, () => problem(409, 'period_closed')),
    );
    const user = userEvent.setup();
    renderApp('/sut/kayitlar/r-1');
    await user.click(await screen.findByRole('button', { name: 'Düzelt' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Yeni miktar (kg)'), '25');
    await user.type(within(dialog).getByLabelText('Gerekçe'), 'Hatalı okuma');
    await user.click(within(dialog).getByRole('button', { name: /Düzeltmeyi kaydet/ }));
    expect(await within(dialog).findByText(/Bu dönem kapalı/, {}, T)).toBeInTheDocument();
  });

  it('404/403 için "bulunamadı ya da yetkiniz yok" gösterir', async () => {
    loginAs(COLLECTOR);
    server.use(http.get(`${API_URL}/api/milk/records/r-1`, () => problem(404, 'not_found')));
    renderApp('/sut/kayitlar/r-1');
    expect(
      await screen.findByText('Kayıt bulunamadı ya da erişim yetkiniz yok', {}, T),
    ).toBeInTheDocument();
  });
});
