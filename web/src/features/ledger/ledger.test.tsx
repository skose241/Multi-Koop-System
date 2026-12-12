import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';

const T = { timeout: 10000 };

const household = { id: 'h-1', memberNo: '1001', displayName: 'Yılmaz Hanesi' };
const period = {
  id: 'p-1',
  startDate: '2026-12-01',
  endDate: '2026-12-31',
  status: 'Open',
  closedAt: null,
};
const summary = {
  carryIn: '-100.00',
  milkEarnings: '1500.50',
  deductions: '300.25',
  payouts: '200.00',
  closingBalance: '900.25',
};

const entry = (id: string, extra: Record<string, unknown> = {}) => ({
  id,
  occurredAt: '2026-12-02T08:00:00Z',
  category: 'ModuleCharge',
  categoryLabel: 'Modül kesintisi',
  direction: 'Debit',
  amount: '300.25',
  signedAmount: '-300.25',
  unit: 'Bag',
  quantity: '3',
  unitPrice: '100.0833',
  paymentMethod: null,
  sourceModule: 'Feed',
  description: 'Yem',
  actorUserId: null,
  actorName: 'Muhasebe Personeli',
  reversesEntryId: null,
  reversesEntryOccurredAt: null,
  isReversed: false,
  canReverse: true,
  createdAt: '2026-12-02T08:00:00Z',
  ...extra,
});

function mockLedger(entries: unknown[], onStatement?: (url: URL) => void) {
  server.use(
    http.get(`${API_URL}/api/ledger/households/h-1/balance`, () =>
      HttpResponse.json({
        household,
        currentPeriod: period,
        current: summary,
        previous: [
          {
            period: {
              ...period,
              id: 'p-0',
              startDate: '2026-11-01',
              endDate: '2026-11-30',
              status: 'Closed',
            },
            summary,
          },
        ],
      }),
    ),
    http.get(`${API_URL}/api/ledger/households/h-1/statement`, ({ request }) => {
      onStatement?.(new URL(request.url));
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

describe('Hane cari hesap dökümü', () => {
  it('çiftçi kendi hanesini görür: ters kayıt düğmesi yok, düzeltme kaydı ve düzeltilen tarih görünür', async () => {
    loginAs(['Ledger.View.Own', 'Households.View.Own'], { householdId: 'h-1' });
    mockLedger([
      entry('e-1', { isReversed: true, canReverse: false }),
      entry('e-2', {
        canReverse: false,
        direction: 'Credit',
        signedAmount: '300.25',
        description: 'Düzeltme kaydı',
        reversesEntryId: 'e-1',
        reversesEntryOccurredAt: '2026-12-02T08:00:00Z',
        actorName: 'Muhasebe Personeli',
      }),
    ]);
    renderApp('/cari-hesabim');
    expect(await screen.findByText(/düzeltilen kayıt: 02\.12\.2026/, {}, T)).toBeInTheDocument();
    expect(screen.getByText('Düzeltme kaydı', { selector: 'span' })).toBeInTheDocument();
    expect(screen.getByText('Ters çevrildi')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Ters çevir/ })).not.toBeInTheDocument();
    // dönem özeti: işaret + renkle ayrılmış tutarlar
    expect(screen.getByText('+900,25 TL')).toBeInTheDocument();
    expect(screen.getByText('Kooperatif haneye borçlu')).toBeInTheDocument();
    expect(screen.getByText('-100,00 TL')).toBeInTheDocument();
  });

  it('muhasebe kaydı gerekçeyle ters çevirir; gerekçe zorunludur', async () => {
    loginAs(['Ledger.View', 'Ledger.Entry.Reverse', 'Households.View']);
    mockLedger([
      entry('e-1'),
      entry('e-3', { category: 'CarryOver', categoryLabel: 'Devir', canReverse: false }),
    ]);
    let body: unknown = null;
    server.use(
      http.post(`${API_URL}/api/ledger/entries/e-1/reverse`, async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({ entryId: 'e-9' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/cari-hesap/h-1');
    // devir kaydı ters çevrilemez: yalnızca bir düğme
    const buttons = await screen.findAllByRole('button', { name: /Ters çevir/ }, T);
    expect(buttons).toHaveLength(1);
    await user.click(buttons[0]!);
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Ters çevir' }));
    expect(await within(dialog).findByText('Gerekçe zorunludur.')).toBeInTheDocument();
    expect(body).toBeNull();
    await user.type(within(dialog).getByRole('textbox'), 'Yanlış kalem girildi');
    await user.click(within(dialog).getByRole('button', { name: 'Ters çevir' }));
    await waitFor(() => expect(body).toEqual({ reason: 'Yanlış kalem girildi' }), T);
  });

  it('dönem seçici sorguya periodId ekler', async () => {
    loginAs(['Ledger.View', 'Households.View']);
    const urls: URL[] = [];
    mockLedger([entry('e-1')], (u) => urls.push(u));
    const user = userEvent.setup();
    renderApp('/cari-hesap/h-1');
    await screen.findByText('Modül kesintisi', {}, T);
    expect(urls[0]!.searchParams.get('periodId')).toBeNull();
    await user.click(screen.getByLabelText('Dönem'));
    await user.click(await screen.findByText(/01\.11\.2026 - 30\.11\.2026 \(kapalı\)/));
    await waitFor(() => expect(urls.at(-1)?.searchParams.get('periodId')).toBe('p-0'), T);
  });

  it('hane detayında "Cari hesap" sekmesi yalnızca izinli kullanıcıda vardır', async () => {
    loginAs(['Households.View']);
    mockLedger([entry('e-1')]);
    renderApp('/haneler/h-1');
    await screen.findByText(/Yılmaz Hanesi/, {}, T);
    expect(screen.queryByRole('tab', { name: 'Cari hesap' })).not.toBeInTheDocument();
  });

  it('hane detayında izinli kullanıcı sekmeyi açıp dökümü görür', async () => {
    loginAs(['Households.View', 'Ledger.View']);
    mockLedger([entry('e-1')]);
    const user = userEvent.setup();
    renderApp('/haneler/h-1');
    await user.click(await screen.findByRole('tab', { name: 'Cari hesap' }, T));
    expect(await screen.findByText('Modül kesintisi', {}, T)).toBeInTheDocument();
  });

  it('ters çevirmede dönem kapalı hatası anlaşılır mesajla gösterilir', async () => {
    loginAs(['Ledger.View', 'Ledger.Entry.Reverse', 'Households.View']);
    mockLedger([entry('e-1')]);
    server.use(
      http.post(`${API_URL}/api/ledger/entries/e-1/reverse`, () => problem(409, 'period_closed')),
    );
    const user = userEvent.setup();
    renderApp('/cari-hesap/h-1');
    await user.click(await screen.findByRole('button', { name: /Ters çevir/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByRole('textbox'), 'Hatalı kayıt');
    await user.click(within(dialog).getByRole('button', { name: 'Ters çevir' }));
    expect(
      await within(dialog).findByText(/Bu dönem kapalı \(kilitli\)/, {}, T),
    ).toBeInTheDocument();
  });
});

describe('Başka haneye erişim', () => {
  it('Own kullanıcı başka hanenin dökümünü açarsa (404) açık mesaj görür', async () => {
    loginAs(['Ledger.View.Own', 'Households.View.Own'], { householdId: 'h-own' });
    server.use(
      http.get(`${API_URL}/api/ledger/households/h-x/balance`, () => problem(404, 'not_found')),
      http.get(`${API_URL}/api/ledger/households/h-x/statement`, () => problem(404, 'not_found')),
      http.get(`${API_URL}/api/households/h-x`, () => problem(404, 'not_found')),
    );
    renderApp('/cari-hesap/h-x');
    expect(
      await screen.findByText('Hane bulunamadı ya da erişim yetkiniz yok', {}, T),
    ).toBeInTheDocument();
  });
});

describe('Bakiyeler listesi', () => {
  it('arama ve dönem sorguya eklenir; izni yoksa açılmaz', async () => {
    loginAs(['Ledger.View']);
    const urls: URL[] = [];
    server.use(
      http.get(`${API_URL}/api/settlement/periods`, () => HttpResponse.json([])),
      http.get(`${API_URL}/api/ledger/balances`, ({ request }) => {
        urls.push(new URL(request.url));
        return HttpResponse.json({
          items: [{ household, summary: { ...summary, closingBalance: '-50.00' } }],
          page: 1,
          pageSize: 20,
          totalCount: 1,
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/cari-hesap');
    expect(await screen.findByText('Yılmaz Hanesi', {}, T)).toBeInTheDocument();
    expect(screen.getByText('-50,00 TL')).toBeInTheDocument();
    await user.type(screen.getByPlaceholderText('Üye no veya ad ile ara'), 'yılmaz{enter}');
    await waitFor(() => expect(urls.at(-1)?.searchParams.get('search')).toBe('yılmaz'), T);
  });

  it('Ledger.View yoksa erişim yok', async () => {
    loginAs(['Ledger.View.Own']);
    renderApp('/cari-hesap');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });
});
