import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';
import { T } from '../cash/testData';

const household = { id: 'h-1', memberNo: '1001', displayName: 'Yılmaz Hanesi' };
const period = {
  id: 'p-1',
  startDate: '2026-12-01',
  endDate: '2026-12-31',
  status: 'Open',
  closedAt: null,
};
const summary = {
  carryIn: '0.00',
  milkEarnings: '0.00',
  deductions: '0.00',
  payouts: '0.00',
  closingBalance: '0.00',
};
const entry = (id: string, extra: Record<string, unknown>) => ({
  id,
  occurredAt: '2026-12-02T08:00:00Z',
  category: 'Payout',
  categoryLabel: 'Ödeme',
  direction: 'Debit',
  amount: '500.00',
  signedAmount: '-500.00',
  unit: null,
  quantity: null,
  unitPrice: null,
  paymentMethod: 'Cash',
  sourceModule: 'Advance',
  description: 'Avans ödemesi',
  actorUserId: null,
  actorName: 'Kasiyer',
  reversesEntryId: null,
  reversesEntryOccurredAt: null,
  isReversed: false,
  canReverse: false,
  createdAt: '2026-12-02T08:00:00Z',
  ...extra,
});

function mockLedger(entries: unknown[], onUrl?: (u: URL) => void) {
  server.use(
    http.get(`${API_URL}/api/ledger/households/h-1/balance`, () =>
      HttpResponse.json({ household, currentPeriod: period, current: summary, previous: [] }),
    ),
    http.get(`${API_URL}/api/ledger/households/h-1/statement`, ({ request }) => {
      onUrl?.(new URL(request.url));
      return HttpResponse.json({
        household,
        period,
        summary,
        entries: { items: entries, page: 1, pageSize: 20, totalCount: entries.length },
      });
    }),
    http.get(`${API_URL}/api/households/h-1`, () =>
      HttpResponse.json({
        household: {
          ...household,
          status: 'Active',
          notificationChannel: 'App',
          responsible: null,
        },
        responsibleHistory: [],
      }),
    ),
  );
}

describe('Cari döküm: avans kayıtları ve kaynak süzgeci', () => {
  it('avans ödemesi etiketi görünür, ters kayıt düğmesi yerine yönlendirme metni çıkar; diğer kayıtta düğme kalır', async () => {
    loginAs(['Ledger.View', 'Ledger.Entry.Reverse', 'Households.View']);
    mockLedger([
      entry('e-1', {}),
      entry('e-2', {
        canReverse: true,
        sourceModule: 'Feed',
        category: 'ModuleCharge',
        categoryLabel: 'Modül kesintisi',
        paymentMethod: null,
        description: 'Yem',
      }),
    ]);
    renderApp('/cari-hesap/h-1');
    expect(await screen.findByText('Avans ekranından geri alınır', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Avans ödemesi', { selector: '.ant-tag' })).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: /Ters çevir/ })).toHaveLength(1);
  });

  it('kaynak süzgeci source parametresini gönderir', async () => {
    loginAs(['Ledger.View', 'Households.View']);
    const urls: URL[] = [];
    mockLedger([entry('e-1', {})], (u) => urls.push(u));
    const user = userEvent.setup();
    renderApp('/cari-hesap/h-1');
    await user.click(await screen.findByLabelText('Kaynak', {}, T));
    await user.click(await screen.findByTitle('Avans', {}, T));
    await waitFor(() => expect(urls.at(-1)!.searchParams.get('source')).toBe('Advance'), T);
    expect(urls[0]!.searchParams.has('source')).toBe(false);
  });
});

describe('Cari döküm: canReverse ve ters kayıt etiketi', () => {
  it('ters çevir düğmesi yalnızca canReverse olan satırda; avans satırında not kalır', async () => {
    loginAs(['Ledger.View', 'Ledger.Entry.Reverse', 'Households.View']);
    mockLedger([
      entry('e-1', { canReverse: true, sourceModule: 'Feed', description: 'Yem' }),
      entry('e-2', { canReverse: false, sourceModule: 'Feed', description: 'Kilitli dönem' }),
      entry('e-3', {}),
    ]);
    renderApp('/cari-hesap/h-1');
    await screen.findByText('Kilitli dönem', {}, T);
    expect(screen.getAllByRole('button', { name: /Ters çevir/ })).toHaveLength(1);
    expect(screen.getByText('Avans ekranından geri alınır')).toBeInTheDocument();
  });

  it('ters kaydın kaynağı Ledger olsa da orijinalin kaynağıyla etiketlenir', async () => {
    loginAs(['Ledger.View', 'Households.View']);
    mockLedger([
      entry('e-1', { isReversed: true }),
      entry('e-2', {
        sourceModule: 'Ledger',
        direction: 'Credit',
        signedAmount: '500.00',
        reversesEntryId: 'e-1',
        reversesEntryOccurredAt: '2026-12-02T08:00:00Z',
        description: 'Avans ödemesi geri alma',
      }),
    ]);
    renderApp('/cari-hesap/h-1');
    await screen.findByText('Avans ödemesi geri alma', {}, T);
    expect(screen.getAllByText('Avans ödemesi', { selector: '.ant-tag' })).toHaveLength(2);
  });
});
