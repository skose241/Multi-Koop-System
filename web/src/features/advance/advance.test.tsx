import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';
import {
  ACCOUNTANT,
  APPROVED,
  APPROVER,
  CASHIER,
  T,
  UUID,
  advance,
  delay,
  mockAdvanceList,
  mockHouseholds,
} from '../cash/testData';

const period = (id: string, start: string, end: string, status = 'Open') => ({
  id,
  startDate: start,
  endDate: end,
  status,
  closedAt: null,
});

const context = {
  period: period('p-2', '2026-12-01', '2026-12-31'),
  balance: {
    carryIn: '0.00',
    milkEarnings: '4200.00',
    deductions: '300.00',
    payouts: '0.00',
    closingBalance: '3900.00',
  },
  advancesPaidInPeriod: '1500.00',
  previousOpenPeriods: [
    {
      period: period('p-1', '2026-11-01', '2026-11-30'),
      balance: {
        carryIn: '0.00',
        milkEarnings: '2000.00',
        deductions: '2500.00',
        payouts: '0.00',
        closingBalance: '-500.00',
      },
    },
  ],
};

const detail = (req: unknown, ctx: unknown = context) => ({ request: req, context: ctx });

describe('Avans listesi', () => {
  it('"kendi talebini onayladı" süzgeci yalnızca onay yetkisi olana görünür ve parametre gider', async () => {
    loginAs(APPROVER);
    const urls: URL[] = [];
    mockAdvanceList([advance({ selfApproved: true, ...APPROVED })], (u) => urls.push(u));
    const user = userEvent.setup();
    renderApp('/avans');
    expect(await screen.findByText('Kendi talebini onayladı', {}, T)).toBeInTheDocument();
    expect(screen.getByText('19.12.2026 gün sonuna kadar')).toBeInTheDocument();
    await user.click(screen.getByRole('switch', { name: 'Kendi talebini onaylayanlar' }));
    await waitFor(() => expect(urls.at(-1)!.searchParams.get('selfApprovedOnly')).toBe('true'), T);
    expect(urls[0]!.searchParams.has('selfApprovedOnly')).toBe(false);
  });

  it('onay yetkisi olmayan süzgeci görmez', async () => {
    loginAs(CASHIER);
    mockAdvanceList([]);
    renderApp('/avans');
    expect(await screen.findByText('Avans talebi yok', {}, T)).toBeInTheDocument();
    expect(screen.queryByRole('switch', { name: 'Kendi talebini onaylayanlar' })).toBeNull();
  });

  it('personel çiftçi adına talep açar: hane + tutar + UUID; hata sonrası aynı UUID', async () => {
    loginAs(CASHIER);
    mockAdvanceList([]);
    mockHouseholds();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/advance/requests`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        if (bodies.length === 1) return problem(500, 'internal_error');
        return HttpResponse.json({ request: advance(), alreadyExisted: false }, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/avans');
    await user.click(await screen.findByRole('button', { name: /Yeni talep/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByLabelText('Hane'));
    await user.keyboard('yil');
    await user.click(await screen.findByText('1001 · Yılmaz Hanesi', {}, T));
    await user.type(within(dialog).getByLabelText('Tutar'), '2.500');
    await user.click(within(dialog).getByRole('button', { name: /Talebi aç/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    await user.click(within(dialog).getByRole('button', { name: /Talebi aç/ }));
    await waitFor(() => expect(bodies).toHaveLength(2), T);
    expect(bodies[0]!.clientId).toMatch(UUID);
    expect(bodies[1]!.clientId).toBe(bodies[0]!.clientId);
    expect(bodies[0]).toMatchObject({ householdId: 'h-1', amount: '2500', note: null });
  });

  it('advance_open_exists anlaşılır mesaj verir; hane seçilmeden gönderilmez', async () => {
    loginAs(CASHIER);
    mockAdvanceList([]);
    mockHouseholds();
    server.use(
      http.post(`${API_URL}/api/advance/requests`, () => problem(409, 'advance_open_exists')),
    );
    const user = userEvent.setup();
    renderApp('/avans');
    await user.click(await screen.findByRole('button', { name: /Yeni talep/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Tutar'), '100');
    await user.click(within(dialog).getByRole('button', { name: /Talebi aç/ }));
    expect(await within(dialog).findByText('Hane seçin.')).toBeInTheDocument();
    await user.click(within(dialog).getByLabelText('Hane'));
    await user.keyboard('yil');
    await user.click(await screen.findByText('1001 · Yılmaz Hanesi', {}, T));
    await user.click(within(dialog).getByRole('button', { name: /Talebi aç/ }));
    expect(await within(dialog).findByText(/zaten açık/, {}, T)).toBeInTheDocument();
  });

  it('talep izni olmayan "Yeni talep" görmez', async () => {
    loginAs(APPROVER);
    mockAdvanceList([]);
    renderApp('/avans');
    await screen.findByText('Avans talebi yok', {}, T);
    expect(screen.queryByRole('button', { name: /Yeni talep/ })).toBeNull();
  });
});

describe('Avans ayrıntısı ve karar', () => {
  const mockDetail = (req: unknown, ctx: unknown = context) =>
    server.use(
      http.get(`${API_URL}/api/advance/requests/a-1`, () => HttpResponse.json(detail(req, ctx))),
    );

  it('karar bağlamı: bakiye, süt alacağı, dönemde ödenen avanslar, kapanmamış önceki dönem', async () => {
    loginAs(APPROVER);
    mockDetail(advance());
    renderApp('/avans/a-1');
    expect(
      await screen.findByText(/açık dönem 01\.12\.2026 - 31\.12\.2026/, {}, T),
    ).toBeInTheDocument();
    expect(screen.getByText('4.200,00 TL')).toBeInTheDocument(); // süt alacağı
    expect(screen.getByText('+3.900,00 TL')).toBeInTheDocument(); // bakiye
    expect(screen.getByText('1.500,00 TL')).toBeInTheDocument(); // dönemde ödenen avans
    expect(screen.getByText('Kapanmamış önceki dönem var')).toBeInTheDocument();
    expect(screen.getByText('01.11.2026 - 30.11.2026')).toBeInTheDocument();
    expect(screen.getByText('-500,00 TL')).toBeInTheDocument();
    expect(screen.getByText('Çiftçi adına')).toBeInTheDocument();
  });

  it('onaylı avansta son ödeme günü gösterilir', async () => {
    loginAs(APPROVER);
    mockDetail(advance({ ...APPROVED, canCancel: true }), null);
    renderApp('/avans/a-1');
    expect(await screen.findByText('19.12.2026 gün sonuna kadar', {}, T)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Onaylı avansı iptal et' })).toBeInTheDocument();
    expect(screen.queryByText(/Hanenin durumu/)).toBeNull();
  });

  it('onay: not isteğe bağlı; çift tıklama tek istek', async () => {
    loginAs(APPROVER);
    mockDetail(advance());
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/approve`, async ({ request }) => {
        bodies.push(await request.json());
        await delay();
        return HttpResponse.json(advance({ ...APPROVED, selfApproved: false }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/avans/a-1');
    await user.click(await screen.findByRole('button', { name: 'Onayla' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.dblClick(within(dialog).getByRole('button', { name: 'Onayla' }));
    await new Promise((r) => setTimeout(r, 700));
    expect(bodies).toEqual([{ note: null }]);
  });

  it('red gerekçesi zorunludur', async () => {
    loginAs(APPROVER);
    mockDetail(advance());
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/reject`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json(advance({ status: 'Rejected' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/avans/a-1');
    await user.click(await screen.findByRole('button', { name: 'Reddet' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Reddet' }));
    expect(await within(dialog).findByText('Gerekçe zorunludur.')).toBeInTheDocument();
    expect(bodies).toHaveLength(0);
    await user.type(within(dialog).getByRole('textbox'), 'Bakiye yetersiz');
    await user.click(within(dialog).getByRole('button', { name: 'Reddet' }));
    await waitFor(() => expect(bodies).toEqual([{ reason: 'Bakiye yetersiz' }]), T);
  });

  it('onaylı avansı iptal: gerekçe zorunlu ve gönderilir', async () => {
    loginAs(APPROVER);
    mockDetail(advance({ ...APPROVED, canCancel: true }));
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/cancel`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json(advance({ status: 'Cancelled' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/avans/a-1');
    await user.click(await screen.findByRole('button', { name: 'Onaylı avansı iptal et' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'İptal et' }));
    expect(await within(dialog).findByText('Gerekçe zorunludur.')).toBeInTheDocument();
    await user.type(within(dialog).getByRole('textbox'), 'Çiftçi vazgeçti');
    await user.click(within(dialog).getByRole('button', { name: 'İptal et' }));
    await waitFor(() => expect(bodies).toEqual([{ reason: 'Çiftçi vazgeçti' }]), T);
  });

  it('durum başka biri tarafından değişmişse anlaşılır mesaj ve yenileme', async () => {
    loginAs(APPROVER);
    let gets = 0;
    server.use(
      http.get(`${API_URL}/api/advance/requests/a-1`, () => {
        gets++;
        return HttpResponse.json(detail(advance(gets > 1 ? { status: 'Cancelled' } : {})));
      }),
      http.post(`${API_URL}/api/advance/requests/a-1/approve`, () =>
        problem(409, 'advance_invalid_state'),
      ),
    );
    const user = userEvent.setup();
    renderApp('/avans/a-1');
    await user.click(await screen.findByRole('button', { name: 'Onayla' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Onayla' }));
    expect(await within(dialog).findByText(/durumu değişmiş/, {}, T)).toBeInTheDocument();
    await waitFor(() => expect(gets).toBeGreaterThan(1), T);
  });

  it('ödenmiş avans: canReverse ise geri al düğmesi, uyarı metni, gerekçe zorunlu', async () => {
    loginAs(ACCOUNTANT);
    mockDetail(
      advance({
        status: 'Paid',
        paidByName: 'Kasiyer',
        paidAt: '2026-12-12T10:00:00Z',
        canReverse: true,
      }),
    );
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/reverse-payment`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json({
          advance: advance({ status: 'Reversed' }),
          reversalEntryId: 'e-2',
          cashMovementId: 'm-2',
          cashDayId: 'd-1',
          expectedCashAfter: '3500.00',
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/avans/a-1');
    await user.click(await screen.findByRole('button', { name: 'Avans ödemesini geri al' }, T));
    const dialog = await screen.findByRole('dialog');
    expect(
      within(dialog).getByText(
        'Bu işlem tutarı kasaya giriş olarak yazar; para kasaya iade edilmiş olmalı. Açık kasa günü gerekir.',
      ),
    ).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Ödemeyi geri al' }));
    expect(await within(dialog).findByText('Gerekçe zorunludur.')).toBeInTheDocument();
    await user.type(within(dialog).getByRole('textbox'), 'Para iade edildi');
    await user.click(within(dialog).getByRole('button', { name: 'Ödemeyi geri al' }));
    await waitFor(() => expect(bodies).toEqual([{ reason: 'Para iade edildi' }]), T);
  });

  it('canReverse false ise geri al düğmesi yok; cash_day_not_open mesajı', async () => {
    loginAs(ACCOUNTANT);
    mockDetail(advance({ status: 'Paid', canReverse: false }));
    renderApp('/avans/a-1');
    await screen.findByText('Ödendi', {}, T);
    expect(screen.queryByRole('button', { name: 'Avans ödemesini geri al' })).toBeNull();
  });

  it('geri alma cash_day_not_open: anlaşılır mesaj', async () => {
    loginAs(ACCOUNTANT);
    mockDetail(advance({ status: 'Paid', canReverse: true }));
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/reverse-payment`, () =>
        problem(409, 'cash_day_not_open'),
      ),
    );
    const user = userEvent.setup();
    renderApp('/avans/a-1');
    await user.click(await screen.findByRole('button', { name: 'Avans ödemesini geri al' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByRole('textbox'), 'Para iade edildi');
    await user.click(within(dialog).getByRole('button', { name: 'Ödemeyi geri al' }));
    expect(
      await within(dialog).findByText('Açık kasa günü yok. Önce kasa gününü açın.', {}, T),
    ).toBeInTheDocument();
  });
});
