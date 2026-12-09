import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { accessTokenStore } from '../../api/session';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';

const T = { timeout: 10000 };

const period = {
  id: 'p-1',
  startDate: '2026-12-01',
  endDate: '2026-12-31',
  status: 'Open',
  closedAt: null,
};

const row = (extra: Record<string, unknown> = {}) => ({
  householdId: 'h-1',
  memberNo: '1001',
  displayName: 'Yılmaz Hanesi',
  recordCount: 10,
  totalKg: '230.500',
  ledgerKg: '228.000',
  hasDifference: true,
  carryIn: '-100.00',
  milkEarnings: '3457.50',
  deductions: '500.25',
  payouts: '0.00',
  closingBalance: '2857.25',
  ...extra,
});

function mockReport() {
  server.use(
    http.get(`${API_URL}/api/settlement/periods`, () =>
      HttpResponse.json([
        { period, hasEnded: false, isCurrent: true, runStatus: null, runRevision: null },
      ]),
    ),
    http.get(`${API_URL}/api/milk/reconciliation`, () =>
      HttpResponse.json({
        period,
        rows: { items: [row()], page: 1, pageSize: 25, totalCount: 1 },
        totals: {
          householdCount: 1,
          recordCount: 10,
          totalKg: '230.500',
          ledgerKg: '228.000',
          milkEarnings: '3457.50',
          deductions: '500.25',
          payouts: '0.00',
          closingBalance: '2857.25',
        },
      }),
    ),
  );
}

describe('Mutabakat raporu', () => {
  beforeEach(() => {
    // jsdom'da yok: indirme bağlantısı için.
    URL.createObjectURL = vi.fn(() => 'blob:test');
    URL.revokeObjectURL = vi.fn();
  });

  it('izni olmayan erişemez', async () => {
    loginAs(['Milk.Record.View']);
    renderApp('/sut/mutabakat');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });

  it('kg (süt kaydı ve cari ayrı), alacak, kesinti, hakediş ve farkı gösterir', async () => {
    loginAs(['Reports.View', 'Ledger.View']);
    mockReport();
    renderApp('/sut/mutabakat');
    expect(await screen.findByText('Yılmaz Hanesi', {}, T)).toBeInTheDocument();
    expect(screen.getAllByText('230,5').length).toBeGreaterThan(0);
    expect(screen.getAllByText('228').length).toBeGreaterThan(0);
    expect(screen.getByText('Fark var')).toBeInTheDocument();
    expect(screen.getAllByText('3.457,50 TL').length).toBeGreaterThan(0);
    expect(screen.getAllByText('500,25 TL').length).toBeGreaterThan(0);
    expect(screen.getAllByText('+2.857,25 TL').length).toBeGreaterThan(0);
  });

  it("Excel indir: ham fetch, Authorization başlığı, dosya adı Content-Disposition'dan", async () => {
    loginAs(['Reports.View', 'Ledger.View']);
    mockReport();
    let auth: string | null = null;
    let body: unknown = null;
    server.use(
      http.post(`${API_URL}/api/milk/reconciliation/export`, async ({ request }) => {
        auth = request.headers.get('Authorization');
        body = await request.json();
        return new HttpResponse(new Uint8Array([80, 75, 3, 4]), {
          headers: {
            'Content-Type': 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
            'Content-Disposition': `attachment; filename="sut-mutabakat-2026-12.xlsx"`,
          },
        });
      }),
    );
    const clicks: string[] = [];
    const click = HTMLAnchorElement.prototype.click;
    HTMLAnchorElement.prototype.click = function (this: HTMLAnchorElement) {
      clicks.push(this.download);
    };
    try {
      const user = userEvent.setup();
      renderApp('/sut/mutabakat');
      await screen.findByText('Yılmaz Hanesi', {}, T);
      await user.click(screen.getByRole('button', { name: /Excel indir/ }));
      await waitFor(() => expect(clicks).toEqual(['sut-mutabakat-2026-12.xlsx']), T);
    } finally {
      HTMLAnchorElement.prototype.click = click;
    }
    expect(auth).toBe(`Bearer ${accessTokenStore.get()}`);
    expect(auth).toMatch(/^Bearer .+/);
    expect(body).toEqual({ periodId: 'p-1' });
    expect(URL.createObjectURL).toHaveBeenCalledTimes(1);
  });

  it('indirme sırasında düğme yükleniyor durumundadır; hatada Türkçe mesaj gösterilir', async () => {
    loginAs(['Reports.View', 'Ledger.View']);
    mockReport();
    let release: () => void = () => {};
    const gate = new Promise<void>((r) => (release = r));
    server.use(
      http.post(`${API_URL}/api/milk/reconciliation/export`, async () => {
        await gate;
        return problem(403, 'forbidden');
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/mutabakat');
    await screen.findByText('Yılmaz Hanesi', {}, T);
    const button = screen.getByRole('button', { name: /Excel indir/ });
    await user.click(button);
    await waitFor(() => expect(button).toBeDisabled(), T);
    release();
    expect(await screen.findByText(/yetkiniz yok/, {}, T)).toBeInTheDocument();
    await waitFor(() => expect(button).toBeEnabled(), T);
  });
});
