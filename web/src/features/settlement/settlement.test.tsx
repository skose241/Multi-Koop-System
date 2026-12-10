import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';

const T = { timeout: 10000 };

const period = (id: string, start: string, end: string, status = 'Open') => ({
  id,
  startDate: start,
  endDate: end,
  status,
  closedAt: null,
});
const P1 = period('p-1', '2026-10-15', '2026-11-14');
const P2 = period('p-2', '2026-11-15', '2026-12-14');

const totals = {
  householdCount: 2,
  carryIn: '0.00',
  milkEarnings: '3000.00',
  deductions: '500.00',
  payouts: '0.00',
  closingBalance: '2500.00',
  totalPayable: '2600.00',
  totalReceivable: '100.00',
};
const run = (extra: Record<string, unknown> = {}) => ({
  id: 'r-1',
  period: P1,
  status: 'Draft',
  revision: 3,
  preparedAt: '2026-11-20T10:00:00Z',
  preparedByName: 'Muhasebe',
  approvedAt: null,
  approvedByName: null,
  isStale: false,
  totals,
  ...extra,
});
const detail = (r = run()) => ({
  run: r,
  lines: {
    items: [
      {
        householdId: 'h-1',
        memberNo: '1001',
        displayName: 'Yılmaz Hanesi',
        carryIn: '0.00',
        milkEarnings: '1500.00',
        deductions: '250.00',
        payouts: '0.00',
        closingBalance: '1250.00',
      },
    ],
    page: 1,
    pageSize: 50,
    totalCount: 1,
  },
});

const mockSettlement = (r = run()) =>
  server.use(
    http.get(`${API_URL}/api/settlement/periods/p-1/settlement`, () =>
      HttpResponse.json(detail(r)),
    ),
  );

describe('Dönemler', () => {
  it('kapatılmamış ve bitmiş önceki dönem için uyarı gösterir; durumlar listelenir', async () => {
    loginAs(['Ledger.View', 'Settlement.Prepare']);
    server.use(
      http.get(`${API_URL}/api/settlement/periods`, () =>
        HttpResponse.json([
          { period: P2, hasEnded: false, isCurrent: true, runStatus: null, runRevision: null },
          { period: P1, hasEnded: true, isCurrent: false, runStatus: 'Draft', runRevision: 2 },
        ]),
      ),
      http.get(`${API_URL}/api/settlement/settings`, () =>
        HttpResponse.json({
          startDay: 15,
          isDefault: false,
          updatedAt: null,
          currentPeriod: P2,
          nextPeriodStart: '2026-12-15',
          nextPeriodEnd: '2027-01-14',
        }),
      ),
    );
    renderApp('/donemler');
    expect(await screen.findByText('Kapatılmamış önceki dönem var', {}, T)).toBeInTheDocument();
    expect(screen.getByText(/Taslak \(revizyon 2\)/)).toBeInTheDocument();
    expect(screen.getByText('Şimdiki')).toBeInTheDocument();
    // ayarlar ayrı bir istekle gelir; dönem listesinden sonra yüklenebilir
    expect(await screen.findByText(/Her ayın 15\. günü/, {}, T)).toBeInTheDocument();
    expect(screen.getByText('15.12.2026 - 14.01.2027')).toBeInTheDocument();
    // başlangıç günü yalnızca YK iznidir
    expect(
      screen.queryByRole('button', { name: /Başlangıç gününü değiştir/ }),
    ).not.toBeInTheDocument();
  });

  it('YK dönem başlangıç gününü kaydeder', async () => {
    loginAs(['Ledger.View', 'Settlement.Approve', 'Settlement.PeriodSettings.Manage']);
    let body: unknown = null;
    server.use(
      http.get(`${API_URL}/api/settlement/periods`, () => HttpResponse.json([])),
      http.get(`${API_URL}/api/settlement/settings`, () =>
        HttpResponse.json({
          startDay: 1,
          isDefault: true,
          updatedAt: null,
          currentPeriod: null,
          nextPeriodStart: '2026-12-01',
          nextPeriodEnd: '2026-12-31',
        }),
      ),
      http.put(`${API_URL}/api/settlement/settings`, async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({
          startDay: 15,
          isDefault: false,
          updatedAt: '2026-12-08T10:00:00Z',
          currentPeriod: null,
          nextPeriodStart: '2026-12-15',
          nextPeriodEnd: '2027-01-14',
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/donemler');
    await user.click(await screen.findByRole('button', { name: /Başlangıç gününü değiştir/ }, T));
    const dialog = await screen.findByRole('dialog');
    const input = within(dialog).getByLabelText('Başlangıç günü');
    await user.clear(input);
    await user.type(input, '15');
    await user.click(within(dialog).getByRole('button', { name: 'Kaydet' }));
    await waitFor(() => expect(body).toEqual({ startDay: 15 }), T);
  });

  it('başlangıç günü değiştikçe kaydetmeden sonraki dönem önizlemesi sunucudan gelir', async () => {
    loginAs(['Ledger.View', 'Settlement.Approve', 'Settlement.PeriodSettings.Manage']);
    const previews: (string | null)[] = [];
    server.use(
      http.get(`${API_URL}/api/settlement/periods`, () => HttpResponse.json([])),
      http.get(`${API_URL}/api/settlement/settings`, ({ request }) => {
        const p = new URL(request.url).searchParams.get('previewStartDay');
        previews.push(p);
        return HttpResponse.json({
          startDay: 1,
          isDefault: true,
          updatedAt: null,
          currentPeriod: null,
          nextPeriodStart: p ? `2026-12-${p.padStart(2, '0')}` : '2026-12-01',
          nextPeriodEnd: '2027-01-14',
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/donemler');
    await user.click(await screen.findByRole('button', { name: /Başlangıç gününü değiştir/ }, T));
    const dialog = await screen.findByRole('dialog');
    const input = within(dialog).getByLabelText('Başlangıç günü');
    await user.clear(input);
    await user.type(input, '15');
    expect(
      await within(dialog).findByText('Yeni ayarla sonraki dönem: 15.12.2026 - 14.01.2027', {}, T),
    ).toBeInTheDocument();
    expect(previews).toContain('15');
  });
});

describe('Hakediş akışı', () => {
  it('taslak hazırlanmamışsa muhasebe taslağı hazırlar; sonra tablo görünür', async () => {
    loginAs(['Ledger.View', 'Settlement.Prepare']);
    let prepared = false;
    server.use(
      http.get(`${API_URL}/api/settlement/periods/p-1/settlement`, () =>
        prepared
          ? HttpResponse.json(detail())
          : problem(404, 'not_found', {
              detail: 'Bu dönem için hakediş taslağı henüz hazırlanmadı.',
            }),
      ),
      http.post(`${API_URL}/api/settlement/periods/p-1/prepare`, () => {
        prepared = true;
        return HttpResponse.json(run());
      }),
    );
    const user = userEvent.setup();
    renderApp('/donemler/p-1');
    await user.click(await screen.findByRole('button', { name: 'Taslağı hazırla' }, T));
    expect(await screen.findByText('Yılmaz Hanesi', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Revizyon')).toBeInTheDocument();
  });

  it('eski (stale) taslakta belirgin uyarı çıkar, onay kapalıdır; yeniden hazırla çalışır', async () => {
    loginAs(['Ledger.View', 'Settlement.Prepare', 'Settlement.Approve']);
    let fresh = false;
    server.use(
      http.get(`${API_URL}/api/settlement/periods/p-1/settlement`, () =>
        HttpResponse.json(detail(run({ isStale: !fresh, revision: fresh ? 4 : 3 }))),
      ),
      http.post(`${API_URL}/api/settlement/periods/p-1/prepare`, () => {
        fresh = true;
        return HttpResponse.json(run({ revision: 4 }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/donemler/p-1');
    expect(await screen.findByText('Taslak güncel değil', {}, T)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Onayla ve kilitle' })).toBeDisabled();
    await user.click((await screen.findAllByRole('button', { name: 'Yeniden hazırla' }))[0]!);
    await waitFor(
      () => expect(screen.queryByText('Taslak güncel değil')).not.toBeInTheDocument(),
      T,
    );
    expect(screen.getByRole('button', { name: 'Onayla ve kilitle' })).toBeEnabled();
  });

  it('YK onaylar: pencere geri alınamaz uyarısı verir ve görülen revizyonu gönderir', async () => {
    loginAs(['Ledger.View', 'Settlement.Approve']);
    let body: unknown = null;
    let approved = false;
    server.use(
      http.get(`${API_URL}/api/settlement/periods/p-1/settlement`, () =>
        HttpResponse.json(
          detail(
            approved
              ? run({
                  status: 'Approved',
                  approvedAt: '2026-12-08T10:00:00Z',
                  approvedByName: 'YK',
                })
              : run(),
          ),
        ),
      ),
      http.post(`${API_URL}/api/settlement/periods/p-1/approve`, async ({ request }) => {
        body = await request.json();
        approved = true;
        return HttpResponse.json(run({ status: 'Approved' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/donemler/p-1');
    // muhasebe düğmesi yok
    await user.click(await screen.findByRole('button', { name: 'Onayla ve kilitle' }, T));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/geri alınamaz/)).toBeInTheDocument();
    expect(within(dialog).getByText(/revizyon 3/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Onayla ve kilitle' }));
    await waitFor(() => expect(body).toEqual({ revision: 3 }), T);
    expect(
      await screen.findByText('Hakediş onaylandı ve dönem kilitlendi.', {}, T),
    ).toBeInTheDocument();
  });

  it('onayda çift tıklama tek istek gönderir', async () => {
    loginAs(['Ledger.View', 'Settlement.Approve']);
    mockSettlement();
    let calls = 0;
    server.use(
      http.post(`${API_URL}/api/settlement/periods/p-1/approve`, async () => {
        calls++;
        await new Promise((r) => setTimeout(r, 300));
        return HttpResponse.json(run({ status: 'Approved' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/donemler/p-1');
    await user.click(await screen.findByRole('button', { name: 'Onayla ve kilitle' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.dblClick(within(dialog).getByRole('button', { name: 'Onayla ve kilitle' }));
    await waitFor(() => expect(calls).toBeGreaterThanOrEqual(1), T);
    await new Promise((r) => setTimeout(r, 500));
    expect(calls).toBe(1);
  });

  it('onayda 409 stale_settlement_draft: "yeniden hazırlayın" mesajı gösterilir', async () => {
    loginAs(['Ledger.View', 'Settlement.Approve']);
    mockSettlement();
    server.use(
      http.post(`${API_URL}/api/settlement/periods/p-1/approve`, () =>
        problem(409, 'stale_settlement_draft', { detail: 'sunucu metni' }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/donemler/p-1');
    await user.click(await screen.findByRole('button', { name: 'Onayla ve kilitle' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Onayla ve kilitle' }));
    expect(
      await screen.findByText(/Taslak güncel değil; .*yeniden hazırlayın/, {}, T),
    ).toBeInTheDocument();
  });

  it('onayda 409 period_closed ayrı mesajla gösterilir', async () => {
    loginAs(['Ledger.View', 'Settlement.Approve']);
    mockSettlement();
    server.use(
      http.post(`${API_URL}/api/settlement/periods/p-1/approve`, () =>
        problem(409, 'period_closed'),
      ),
    );
    const user = userEvent.setup();
    renderApp('/donemler/p-1');
    await user.click(await screen.findByRole('button', { name: 'Onayla ve kilitle' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Onayla ve kilitle' }));
    expect(await screen.findByText(/Bu dönem kapalı \(kilitli\)/, {}, T)).toBeInTheDocument();
    expect(screen.queryByText(/Taslak güncel değil;/)).not.toBeInTheDocument();
  });

  it('izinsiz kullanıcı hakediş sayfasını açamaz', async () => {
    loginAs(['Ledger.View.Own']);
    renderApp('/donemler/p-1');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });
});
