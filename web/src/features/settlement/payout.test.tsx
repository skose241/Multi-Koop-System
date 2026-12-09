import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';

const T = { timeout: 10000 };
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

function mockBase() {
  server.use(
    http.get(`${API_URL}/api/households`, () =>
      HttpResponse.json({
        items: [{ id: 'h-1', memberNo: '1001', displayName: 'Yılmaz Hanesi', status: 'Active' }],
        page: 1,
        pageSize: 20,
        totalCount: 1,
      }),
    ),
    http.get(`${API_URL}/api/ledger/households/h-1/balance`, () =>
      HttpResponse.json({
        household: { id: 'h-1', memberNo: '1001', displayName: 'Yılmaz Hanesi' },
        currentPeriod: null,
        current: {
          carryIn: '0',
          milkEarnings: '1000.00',
          deductions: '0',
          payouts: '0',
          closingBalance: '1000.00',
        },
        previous: [],
      }),
    ),
  );
}

async function fill(user: ReturnType<typeof userEvent.setup>, amount: string) {
  await user.click(await screen.findByLabelText('Hane', {}, T));
  await user.click(await screen.findByText('1001 - Yılmaz Hanesi', {}, T));
  await user.type(screen.getByLabelText('Tutar'), amount);
  await user.click(screen.getByRole('button', { name: 'Ödemeyi kaydet' }));
}

describe('Ödeme kaydı', () => {
  it('izni yoksa sayfa açılmaz', async () => {
    loginAs(['Ledger.View']);
    renderApp('/odemeler');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });

  it('requestId (UUID) gönderir; başarıdan sonra yeni ödeme için yeni requestId üretir', async () => {
    loginAs(['Settlement.Payout.Record', 'Ledger.View', 'Households.View']);
    mockBase();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/settlement/payouts`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json({
          entryId: 'e-1',
          alreadyExisted: false,
          remainingBalance: '600.00',
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/odemeler');
    await fill(user, '400,5');
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toMatchObject({ householdId: 'h-1', amount: '400.5', method: 'Cash' });
    expect(bodies[0]?.requestId).toMatch(UUID);
    expect(await screen.findByText(/Kalan bakiye/, {}, T)).toBeInTheDocument();
    await fill(user, '10');
    await waitFor(() => expect(bodies).toHaveLength(2), T);
    expect(bodies[1]?.requestId).toMatch(UUID);
    expect(bodies[1]?.requestId).not.toBe(bodies[0]?.requestId);
  });

  it('bakiye aşımında sunucu hatası gösterilir ve tekrar denemede aynı requestId kullanılır', async () => {
    loginAs(['Settlement.Payout.Record', 'Ledger.View', 'Households.View']);
    mockBase();
    const ids: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/settlement/payouts`, async ({ request }) => {
        ids.push(((await request.json()) as { requestId: string }).requestId);
        return problem(409, 'conflict', {
          detail: 'Ödeme tutarı hanenin ödenecek bakiyesini aşıyor (ödenebilecek: 1.000,00 TL).',
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/odemeler');
    await fill(user, '5000');
    expect(await screen.findByText(/bakiyesini aşıyor/, {}, T)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Ödemeyi kaydet' }));
    await waitFor(() => expect(ids).toHaveLength(2), T);
    expect(ids[0]).toBe(ids[1]);
  });
  it.each([
    ['1.500', '1500'],
    ['1.234,56', '1234.56'],
  ])('tutar "%s" sunucuya "%s" olarak gider', async (typed, sent) => {
    loginAs(['Settlement.Payout.Record', 'Ledger.View', 'Households.View']);
    mockBase();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/settlement/payouts`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json({ entryId: 'e-1', alreadyExisted: false, remainingBalance: '0' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/odemeler');
    await fill(user, typed);
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]?.amount).toBe(sent);
  });

  it('2 ondalığı aşan veya belirsiz tutar alan hatası verir, istek gitmez', async () => {
    loginAs(['Settlement.Payout.Record', 'Ledger.View', 'Households.View']);
    mockBase();
    let calls = 0;
    server.use(
      http.post(`${API_URL}/api/settlement/payouts`, () => {
        calls++;
        return HttpResponse.json({ entryId: 'e-1', alreadyExisted: false, remainingBalance: '0' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/odemeler');
    await fill(user, '10,123');
    expect(
      await screen.findByText('En fazla 2 ondalık basamak girilebilir.', {}, T),
    ).toBeInTheDocument();
    await user.clear(screen.getByLabelText('Tutar'));
    await user.type(screen.getByLabelText('Tutar'), '1,2,3');
    await user.click(screen.getByRole('button', { name: 'Ödemeyi kaydet' }));
    expect(await screen.findByText('Birden fazla virgül girilemez.', {}, T)).toBeInTheDocument();
    expect(calls).toBe(0);
  });

  it('çift tıklamada tek istek gider', async () => {
    loginAs(['Settlement.Payout.Record', 'Ledger.View', 'Households.View']);
    mockBase();
    let calls = 0;
    server.use(
      http.post(`${API_URL}/api/settlement/payouts`, async () => {
        calls++;
        await new Promise((r) => setTimeout(r, 300));
        return HttpResponse.json({ entryId: 'e-1', alreadyExisted: false, remainingBalance: '0' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/odemeler');
    await user.click(await screen.findByLabelText('Hane', {}, T));
    await user.click(await screen.findByText('1001 - Yılmaz Hanesi', {}, T));
    await user.type(screen.getByLabelText('Tutar'), '10');
    await user.dblClick(screen.getByRole('button', { name: 'Ödemeyi kaydet' }));
    await screen.findByText(/Kalan bakiye/, {}, T);
    expect(calls).toBe(1);
  });
});
