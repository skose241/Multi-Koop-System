import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';
import { turkeyToday } from '../../lib/turkeyTime';
import { CASHIER, T, UUID, delay, mockHouseholds, paged } from '../cash/testData';

const sale = (over: Record<string, unknown> = {}) => ({
  id: 's-1',
  clientId: 'c-1',
  householdId: 'h-1',
  memberNo: '1001',
  householdName: 'Yılmaz Hanesi',
  amount: '1250.50',
  receiptNo: 'F-100',
  description: 'Market alışverişi',
  saleDate: '2026-12-12',
  createdByUserId: 'u-1',
  createdByName: 'Kasiyer',
  createdAt: '2026-12-12T08:00:00Z',
  isCancelled: false,
  cancelledAt: null,
  cancelledByName: null,
  cancelReason: null,
  ledgerEntryId: 'e-1',
  canCancel: true,
  ...over,
});

const list = (items: unknown[]) => ({
  page: paged(items),
  activeCount: items.length,
  activeTotal: '1250.50',
});

function mockList(items: unknown[] = [], onUrl?: (u: URL) => void) {
  server.use(
    http.get(`${API_URL}/api/shop/credit-sales`, ({ request }) => {
      onUrl?.(new URL(request.url));
      return HttpResponse.json(list(items));
    }),
  );
}

async function fillForm(user: ReturnType<typeof userEvent.setup>, receipt = 'F-100') {
  await user.click(await screen.findByLabelText('Hane', {}, T));
  await user.keyboard('yil');
  await user.click(await screen.findByText('1001 · Yılmaz Hanesi', {}, T));
  await user.type(screen.getByLabelText('Tutar'), '1.250,50');
  await user.type(screen.getByLabelText('Fiş no'), receipt);
}

describe('Veresiye satış', () => {
  it('izni olmayan sayfaya erişemez', async () => {
    loginAs(['Households.View.Basic']);
    renderApp('/veresiye');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });

  it('yalnızca aktif hane aranır (pasif hane seçilemez)', async () => {
    loginAs(CASHIER);
    mockList();
    let url: URL | null = null;
    server.use(
      http.get(`${API_URL}/api/households`, ({ request }) => {
        url = new URL(request.url);
        return HttpResponse.json(paged([]));
      }),
    );
    const user = userEvent.setup();
    renderApp('/veresiye');
    await user.click(await screen.findByLabelText('Hane', {}, T));
    await user.keyboard('yil');
    await waitFor(() => expect(url).not.toBeNull(), T);
    expect(url!.searchParams.get('status')).toBe('Active');
  });

  it('tutar noktalı string gider; UUID hata sonrası aynı kalır, başarıda yenilenir', async () => {
    loginAs(CASHIER);
    mockList();
    mockHouseholds();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/shop/credit-sales`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        if (bodies.length === 1) return problem(500, 'internal_error');
        return HttpResponse.json({ sale: sale(), alreadyExisted: false }, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/veresiye');
    await fillForm(user);
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(await screen.findByText(/Sunucu bir hata/, {}, T)).toBeInTheDocument();

    // Yanıt kaybolduysa aynı UUID ile tekrar.
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(2), T);
    expect(bodies[0]!.clientId).toMatch(UUID);
    expect(bodies[1]!.clientId).toBe(bodies[0]!.clientId);
    expect(bodies[0]).toMatchObject({
      householdId: 'h-1',
      amount: '1250.50',
      receiptNo: 'F-100',
      description: null,
      saleDate: turkeyToday(),
    });
    expect(await screen.findByText('Satış kaydedildi.', {}, T)).toBeInTheDocument();

    // Başarıdan sonra yeni satış: yeni UUID.
    await fillForm(user, 'F-101');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(3), T);
    expect(bodies[2]!.clientId).not.toBe(bodies[0]!.clientId);
  });

  it('alreadyExisted: tekrar gönderimde ikinci kayıt yazılmadı bilgisi gösterilir', async () => {
    loginAs(CASHIER);
    mockList();
    mockHouseholds();
    server.use(
      http.post(`${API_URL}/api/shop/credit-sales`, () =>
        HttpResponse.json({ sale: sale(), alreadyExisted: true }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/veresiye');
    await fillForm(user);
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    expect(
      await screen.findByText(/daha önce zaten kaydedilmişti; ikinci kez/, {}, T),
    ).toBeInTheDocument();
  });

  it('çift tıklama/Enter tek istek gönderir', async () => {
    loginAs(CASHIER);
    mockList();
    mockHouseholds();
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/shop/credit-sales`, async () => {
        posts++;
        await delay();
        return HttpResponse.json({ sale: sale(), alreadyExisted: false }, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/veresiye');
    await fillForm(user);
    await user.dblClick(screen.getByRole('button', { name: /Kaydet/ }));
    await new Promise((r) => setTimeout(r, 700));
    expect(posts).toBe(1);
  });

  it('boş tutar, hane ve fiş no alan hatası verir, istek atmaz', async () => {
    loginAs(CASHIER);
    mockList();
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/shop/credit-sales`, () => {
        posts++;
        return HttpResponse.json({});
      }),
    );
    const user = userEvent.setup();
    renderApp('/veresiye');
    await user.click(await screen.findByRole('button', { name: /Kaydet/ }, T));
    expect(await screen.findByText('Hane seçin.', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Tutar girin.')).toBeInTheDocument();
    expect(screen.getByText('Fiş no girin.')).toBeInTheDocument();
    expect(posts).toBe(0);
  });

  it.each([
    ['receipt_no_exists', 409, /aynı fiş numarasıyla/],
    ['shop_backdate_limit', 403, /en fazla 2 gün öncesine/],
    ['period_closed', 409, /dönem kapalı/],
  ])('%s hatası anlaşılır mesaj verir', async (code, status, pattern) => {
    loginAs(CASHIER);
    mockList();
    mockHouseholds();
    server.use(http.post(`${API_URL}/api/shop/credit-sales`, () => problem(status, code)));
    const user = userEvent.setup();
    renderApp('/veresiye');
    await fillForm(user);
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    expect(await screen.findByText(pattern, {}, T)).toBeInTheDocument();
  });

  it('liste: yalnızca canCancel olan satırda iptal düğmesi; gerekçeyle iptal, çift tıklama tek istek', async () => {
    loginAs(CASHIER);
    let url: URL | null = null;
    mockList(
      [
        sale(),
        sale({ id: 's-2', receiptNo: 'F-200', canCancel: false, createdByName: 'Başka Kasiyer' }),
        sale({
          id: 's-3',
          receiptNo: 'F-300',
          canCancel: false,
          isCancelled: true,
          cancelledByName: 'Muhasebe',
          cancelReason: 'Yanlış hane',
        }),
      ],
      (u) => (url = u),
    );
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/shop/credit-sales/s-1/cancel`, async ({ request }) => {
        bodies.push(await request.json());
        await delay();
        return HttpResponse.json(sale({ isCancelled: true }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/veresiye');
    expect(await screen.findByText('F-200', {}, T)).toBeInTheDocument();
    expect(url!.searchParams.get('includeCancelled')).toBe('false');
    expect(screen.getAllByRole('button', { name: /İptal et/ })).toHaveLength(1);
    expect(screen.getByText('Yanlış hane')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: /İptal et/ }));
    const dialog = await screen.findByRole('dialog');
    // gerekçe zorunlu
    await user.click(within(dialog).getByRole('button', { name: /Satışı iptal et/ }));
    expect(await within(dialog).findByText('Gerekçe zorunludur.')).toBeInTheDocument();
    expect(bodies).toHaveLength(0);
    await user.type(within(dialog).getByRole('textbox'), 'Yanlış hane girildi');
    await user.dblClick(within(dialog).getByRole('button', { name: /Satışı iptal et/ }));
    await new Promise((r) => setTimeout(r, 700));
    expect(bodies).toEqual([{ reason: 'Yanlış hane girildi' }]);
  });

  it('muhasebe (Ledger.View) giriş formunu görmez, listeyi görür', async () => {
    loginAs(['Ledger.View', 'Ledger.Entry.Reverse']);
    mockList([sale()]);
    renderApp('/veresiye');
    expect(await screen.findByText('F-100', {}, T)).toBeInTheDocument();
    expect(screen.queryByText('Veresiye satış gir')).not.toBeInTheDocument();
  });
});
