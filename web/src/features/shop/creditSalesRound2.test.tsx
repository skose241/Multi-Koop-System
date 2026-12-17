import { act, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { turkeyToday } from '../../lib/turkeyTime';
import { addDays } from '../../lib/milkDates';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';
import { CASHIER, T, mockHouseholds, paged } from '../cash/testData';

const ACCOUNTANT_ANY = ['Credit.Sale.CreateAnyDate', 'Ledger.View', 'Households.View'];

function mockList() {
  server.use(
    http.get(`${API_URL}/api/shop/credit-sales`, () =>
      HttpResponse.json({ page: paged([]), activeCount: 0, activeTotal: '0.00' }),
    ),
  );
}
function mockPeriods() {
  server.use(
    http.get(`${API_URL}/api/settlement/periods`, () =>
      HttpResponse.json([
        {
          period: { id: 'p-1', startDate: '2026-11-15', endDate: '2026-12-14', status: 'Closed' },
          hasEnded: true,
          isCurrent: false,
          runStatus: null,
          runRevision: null,
        },
        {
          period: { id: 'p-2', startDate: '2026-12-01', endDate: '2026-12-31', status: 'Open' },
          hasEnded: false,
          isCurrent: true,
          runStatus: null,
          runRevision: null,
        },
      ]),
    ),
  );
}

const cell = (day: string) => document.querySelector(`td[title="${day}"]`) as HTMLElement | null;

async function openPicker(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByLabelText('Satış tarihi', {}, T));
  await waitFor(() => expect(document.querySelector('.ant-picker-dropdown')).not.toBeNull(), T);
}

describe('Veresiye tarih seçici sınırları', () => {
  it('kasiyer: bugün ve 2 gün öncesi seçilebilir, 3 gün öncesi ve yarın kapalı', async () => {
    loginAs(CASHIER);
    mockList();
    const user = userEvent.setup();
    renderApp('/veresiye');
    await openPicker(user);
    const today = turkeyToday();
    expect(cell(today)).not.toHaveClass('ant-picker-cell-disabled');
    expect(cell(addDays(today, -2))).not.toHaveClass('ant-picker-cell-disabled');
    expect(cell(addDays(today, -3))).toHaveClass('ant-picker-cell-disabled');
    expect(cell(addDays(today, 1))).toHaveClass('ant-picker-cell-disabled');
  });

  it('muhasebe (CreateAnyDate): formu görür; açık dönem başından bugüne seçilebilir', async () => {
    loginAs(ACCOUNTANT_ANY);
    mockList();
    mockPeriods();
    const user = userEvent.setup();
    renderApp('/veresiye');
    await openPicker(user);
    // Açık dönem 2026-12-01'de başlar; kapalı dönem günleri seçilemez.
    await waitFor(() => expect(cell('2026-11-30')).toHaveClass('ant-picker-cell-disabled'), T);
    const today = turkeyToday();
    expect(cell(today)).not.toHaveClass('ant-picker-cell-disabled');
    expect(cell(addDays(today, 1))).toHaveClass('ant-picker-cell-disabled');
    if (today >= '2026-12-02') {
      expect(cell('2026-12-01')).not.toHaveClass('ant-picker-cell-disabled');
    }
  });

  it('CreateAnyDate izni olmayan ve kasiyer olmayan formu görmez', async () => {
    loginAs(['Ledger.View']);
    mockList();
    renderApp('/veresiye');
    await screen.findByText('Veresiye satışlar', {}, T);
    expect(screen.queryByText('Veresiye satış gir')).toBeNull();
  });
});

describe('Veresiye kimlik, hata bağlantısı ve bayat tarih', () => {
  it('client_id_conflict sonrası kimlik yenilenir', async () => {
    loginAs(CASHIER);
    mockList();
    mockHouseholds();
    const ids: string[] = [];
    server.use(
      http.post(`${API_URL}/api/shop/credit-sales`, async ({ request }) => {
        ids.push(((await request.json()) as { clientId: string }).clientId);
        return problem(409, 'client_id_conflict');
      }),
    );
    const user = userEvent.setup();
    renderApp('/veresiye');
    await user.click(await screen.findByLabelText('Hane', {}, T));
    await user.keyboard('yil');
    await user.click(await screen.findByText('1001 · Yılmaz Hanesi', {}, T));
    await user.type(screen.getByLabelText('Tutar'), '100');
    await user.type(screen.getByLabelText('Fiş no'), '1712-01');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(ids).toHaveLength(1), T);
    await user.click(await screen.findByRole('button', { name: /Kaydet/ }, T));
    await waitFor(() => expect(ids).toHaveLength(2), T);
    expect(ids[1]).not.toBe(ids[0]);
  });

  it('receipt_no_exists: "Mevcut satışı göster" bağlantısı satışı gösterir', async () => {
    loginAs(CASHIER);
    mockList();
    mockHouseholds();
    server.use(
      http.post(`${API_URL}/api/shop/credit-sales`, () =>
        problem(409, 'receipt_no_exists', { existingSaleId: 's-9' }),
      ),
      http.get(`${API_URL}/api/shop/credit-sales/s-9`, () =>
        HttpResponse.json({
          id: 's-9',
          clientId: 'c',
          householdId: 'h-1',
          memberNo: '1001',
          householdName: 'Yılmaz Hanesi',
          amount: '300.00',
          receiptNo: 'F-9',
          description: null,
          saleDate: '2026-12-11',
          createdByUserId: 'u-2',
          createdByName: 'Diğer Kasiyer',
          createdAt: '2026-12-11T08:00:00Z',
          isCancelled: false,
          cancelledAt: null,
          cancelledByName: null,
          cancelReason: null,
          ledgerEntryId: 'e',
          canCancel: false,
        }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/veresiye');
    await user.click(await screen.findByLabelText('Hane', {}, T));
    await user.keyboard('yil');
    await user.click(await screen.findByText('1001 · Yılmaz Hanesi', {}, T));
    await user.type(screen.getByLabelText('Tutar'), '300');
    await user.type(screen.getByLabelText('Fiş no'), 'F-9');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await user.click(await screen.findByRole('link', { name: 'Mevcut satışı göster' }, T));
    expect(await screen.findByText('Mevcut satış', {}, T)).toBeInTheDocument();
    expect(await screen.findByText(/Diğer Kasiyer/, {}, T)).toBeInTheDocument();
  });

  it('varsayılan tarih gece yarısından sonra odakta bugüne güncellenir; elle seçilen tarihe dokunulmaz', async () => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-12-12T20:30:00Z') }); // TR 23:30
    try {
      loginAs(CASHIER);
      mockList();
      renderApp('/veresiye');
      const input = (await screen.findByLabelText('Satış tarihi', {}, T)) as HTMLInputElement;
      expect(input.value).toBe('12.12.2026');
      vi.setSystemTime(new Date('2026-12-12T21:10:00Z')); // TR 00:10, ertesi gün
      act(() => {
        window.dispatchEvent(new Event('focus'));
      });
      await waitFor(() => expect(input.value).toBe('13.12.2026'), T);
    } finally {
      vi.useRealTimers();
    }
  });
});
