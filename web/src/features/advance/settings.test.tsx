import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';
import { T, delay } from '../cash/testData';

function mockSettlement() {
  server.use(
    http.get(`${API_URL}/api/settlement/periods`, () => HttpResponse.json([])),
    http.get(`${API_URL}/api/settlement/settings`, () =>
      HttpResponse.json({
        startDay: 15,
        isDefault: false,
        updatedAt: null,
        currentPeriod: null,
        nextPeriodStart: '2026-12-15',
        nextPeriodEnd: '2027-01-14',
      }),
    ),
  );
}

describe('Avans süre ayarı', () => {
  it('yalnızca görme yetkisi olan değiştirme düğmesini görmez', async () => {
    loginAs(['Ledger.View', 'Advance.Approve']);
    mockSettlement();
    server.use(
      http.get(`${API_URL}/api/advance/settings`, () =>
        HttpResponse.json({ expiryDays: 7, isDefault: true, updatedAt: null }),
      ),
    );
    renderApp('/donemler');
    expect(await screen.findByText(/7 gün \(varsayılan\)/, {}, T)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Süreyi değiştir' })).toBeNull();
  });

  it('avans izni olmayan kart görmez', async () => {
    loginAs(['Ledger.View']);
    mockSettlement();
    renderApp('/donemler');
    await screen.findByText(/Her ayın 15\. günü/, {}, T);
    expect(screen.queryByText('Avans ayarı')).toBeNull();
  });

  it('YK süreyi kaydeder (çift tıklamada tek istek); sunucu hatası gösterilir', async () => {
    loginAs(['Ledger.View', 'Settlement.PeriodSettings.Manage']);
    mockSettlement();
    const bodies: unknown[] = [];
    server.use(
      http.get(`${API_URL}/api/advance/settings`, () =>
        HttpResponse.json({ expiryDays: 7, isDefault: true, updatedAt: null }),
      ),
      http.put(`${API_URL}/api/advance/settings`, async ({ request }) => {
        bodies.push(await request.json());
        await delay();
        return HttpResponse.json({
          expiryDays: 10,
          isDefault: false,
          updatedAt: '2026-12-12T10:00:00Z',
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/donemler');
    await user.click(await screen.findByRole('button', { name: 'Süreyi değiştir' }, T));
    const dialog = await screen.findByRole('dialog');
    const input = within(dialog).getByLabelText('Süre (gün)');
    await user.clear(input);
    await user.type(input, '10');
    await user.dblClick(within(dialog).getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    await new Promise((r) => setTimeout(r, 700));
    expect(bodies).toEqual([{ expiryDays: 10 }]);
  });

  it('aralık dışı süre sınıra çekilir (en çok 60) ve sunucu hatası gösterilir', async () => {
    loginAs(['Ledger.View', 'Settlement.PeriodSettings.Manage']);
    mockSettlement();
    const bodies: unknown[] = [];
    server.use(
      http.get(`${API_URL}/api/advance/settings`, () =>
        HttpResponse.json({ expiryDays: 7, isDefault: false, updatedAt: null }),
      ),
      http.put(`${API_URL}/api/advance/settings`, async ({ request }) => {
        bodies.push(await request.json());
        return problem(403, 'forbidden');
      }),
    );
    const user = userEvent.setup();
    renderApp('/donemler');
    await user.click(await screen.findByRole('button', { name: 'Süreyi değiştir' }, T));
    const dialog = await screen.findByRole('dialog');
    const input = within(dialog).getByLabelText('Süre (gün)');
    await user.clear(input);
    await user.type(input, '90');
    await user.click(within(dialog).getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toEqual([{ expiryDays: 60 }]), T);
    expect(
      await within(dialog).findByText('Bu işlem için yetkiniz yok.', {}, T),
    ).toBeInTheDocument();
  });
});
