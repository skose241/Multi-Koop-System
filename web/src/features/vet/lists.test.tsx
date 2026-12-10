import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';
import { T, VET_PERMS, paged, party, priceItems, summary } from './testData';

// jsdom'da canvas yok; grafik bileşeni basit bir yer tutucuyla değiştirilir.
vi.mock('./IncomeChart', () => ({
  default: ({ data }: { data: unknown[] }) => (
    <div data-testid="income-chart">{data.length} nokta</div>
  ),
}));

const customerParty = {
  kind: 'Customer',
  householdId: null,
  customerId: 'c-1',
  memberNo: null,
  name: 'Mehmet Demir',
  phone: '+90555***4567',
  phoneIsMasked: true,
  isActive: true,
};

describe('İşlemlerim listesi', () => {
  it('sunucu toplamları gösterilir; süzgeçler sorguya eklenir', async () => {
    loginAs(VET_PERMS);
    const queries: URLSearchParams[] = [];
    server.use(
      http.get(`${API_URL}/api/vet/records`, ({ request }) => {
        queries.push(new URL(request.url).searchParams);
        return HttpResponse.json({
          records: paged([
            summary(),
            summary({ id: 'r-2', customer: customerParty, description: 'Doğum yardımı' }),
          ]),
          totals: {
            count: 2,
            serviceTotal: '1234.50',
            medicineTotal: '10.00',
            total: '1244.50',
            paid: '200.00',
            outstanding: '1044.50',
          },
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler');
    expect(await screen.findByText('Doğum yardımı', {}, T)).toBeInTheDocument();
    const totals = screen.getByTestId('totals');
    expect(within(totals).getByText('1.234,50 TL')).toBeInTheDocument();
    expect(within(totals).getByText('1.044,50 TL')).toBeInTheDocument();
    expect(screen.getByText('Üye dışı')).toBeInTheDocument();

    await user.click(screen.getByLabelText('Ödeme durumu'));
    await user.click(
      await screen.findByText('Ödenmedi', { selector: '.ant-select-item-option-content' }, T),
    );
    await waitFor(
      () => expect(queries.some((q) => q.get('paymentStatus') === 'Unpaid')).toBe(true),
      T,
    );
    await user.click(screen.getByLabelText('İptal edilenler dahil'));
    await waitFor(
      () => expect(queries.some((q) => q.get('includeCancelled') === 'true')).toBe(true),
      T,
    );
  });
});

describe('Müşteriler', () => {
  it('listede telefon maskeli; ayrıntıda açık telefon gelir', async () => {
    loginAs(VET_PERMS);
    const customer = {
      id: 'c-1',
      name: 'Mehmet Demir',
      phone: '+90555***4567',
      phoneIsMasked: true,
      village: 'Köy',
      note: null,
      isActive: true,
      createdAt: '2026-01-01T00:00:00Z',
    };
    server.use(
      http.get(`${API_URL}/api/vet/customers`, () => HttpResponse.json(paged([customer]))),
      http.get(`${API_URL}/api/vet/customers/c-1`, () =>
        HttpResponse.json({ ...customer, phone: '+905551234567', phoneIsMasked: false }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/musteriler');
    expect(await screen.findByText('+90555***4567', {}, T)).toBeInTheDocument();
    expect(screen.queryByText('+905551234567')).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Ayrıntı' }));
    expect(await screen.findByText('+905551234567', {}, T)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Düzenle' })).toBeInTheDocument();
  });

  it('borç/ödeme özeti sekmesi sunucu toplamlarını ve ödeme bağlantısını gösterir', async () => {
    loginAs(VET_PERMS);
    server.use(
      http.get(`${API_URL}/api/vet/customers`, () => HttpResponse.json(paged([]))),
      http.get(`${API_URL}/api/vet/balances`, () =>
        HttpResponse.json({
          items: paged([
            {
              customer: party,
              recordCount: 3,
              billed: '500.00',
              paid: '200.00',
              outstanding: '300.00',
              lastRecordAt: '2026-12-01T09:00:00Z',
              lastPaymentAt: null,
            },
          ]),
          totalBilled: '500.00',
          totalPaid: '200.00',
          totalOutstanding: '300.00',
        }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/musteriler');
    await user.click(await screen.findByRole('tab', { name: 'Borç / ödeme özeti' }, T));
    expect(await screen.findByText('1001 · Yılmaz Hanesi', {}, T)).toBeInTheDocument();
    expect(screen.getAllByText('300,00 TL').length).toBeGreaterThan(1);
    const inRow = screen.getAllByRole('link', { name: 'Ödeme al' }).find((l) => l.closest('td'));
    expect(inRow).toHaveAttribute('href', '/veteriner/odemeler');
  });
});

describe('Fiyat listem', () => {
  it('değişikliğin yalnızca yeni işlemleri etkilediği belirtilir; yeni fiyat noktalı gider', async () => {
    loginAs(VET_PERMS);
    server.use(http.get(`${API_URL}/api/vet/price-items`, () => HttpResponse.json(priceItems)));
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/vet/price-items/pi-1/price`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json(priceItems[0]);
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/fiyatlar');
    expect(
      await screen.findByText(/yalnızca yeni girilecek işlemleri etkiler/, {}, T),
    ).toBeInTheDocument();
    expect(await screen.findByText('Muayene', {}, T)).toBeInTheDocument();
    await user.click(screen.getAllByRole('button', { name: 'Fiyat değiştir' })[0]!);
    const dialog = await screen.findByRole('dialog');
    const input = within(dialog).getByLabelText('Yeni fiyat');
    await user.clear(input);
    await user.type(input, '175,25');
    await user.click(within(dialog).getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toEqual([{ price: '175.25' }]), T);
  });
});

describe('Gelir takibi', () => {
  it('hizmet/ilaç ayrı, tahsil edilen ve bekleyen sunucudan gelir; grafik tembel yüklenir', async () => {
    loginAs(VET_PERMS);
    const row = {
      periodStart: '2026-12-01',
      recordCount: 4,
      serviceTotal: '1000.00',
      medicineTotal: '500.00',
      total: '1500.00',
      collected: '900.00',
      pending: '600.00',
      cashReceived: '700.00',
    };
    const queries: URLSearchParams[] = [];
    server.use(
      http.get(`${API_URL}/api/vet/reports/income`, ({ request }) => {
        queries.push(new URL(request.url).searchParams);
        return HttpResponse.json({
          from: '2026-12-01',
          to: '2026-12-09',
          groupBy: 'Day',
          rows: [row],
          totals: row,
        });
      }),
    );
    renderApp('/veteriner/gelir');
    const totals = await screen.findByTestId('income-totals', {}, T);
    expect(within(totals).getByText('1.000,00 TL')).toBeInTheDocument();
    expect(within(totals).getByText('500,00 TL')).toBeInTheDocument();
    expect(within(totals).getByText('900,00 TL')).toBeInTheDocument();
    expect(within(totals).getByText('600,00 TL')).toBeInTheDocument();
    expect(await screen.findByTestId('income-chart', {}, T)).toHaveTextContent('2 nokta');
    expect(queries[0]!.get('groupBy')).toBe('Day');
    expect(queries[0]!.get('from')).toMatch(/^\d{4}-\d{2}-01$/);
  });
});

describe('Yaklaşan kontroller (veteriner)', () => {
  it('gecikmiş kontrol işaretlenir; işleme bağlantı verir', async () => {
    loginAs(VET_PERMS);
    server.use(
      http.get(`${API_URL}/api/vet/upcoming-checks`, () =>
        HttpResponse.json([
          {
            recordId: 'r-1',
            checkDate: '2026-12-05',
            checkKind: 'Vaccination',
            customer: party,
            animalTags: ['TR1234'],
            description: 'Şap aşısı',
            isOverdue: true,
          },
        ]),
      ),
    );
    renderApp('/veteriner/kontroller');
    expect(await screen.findByText('Şap aşısı', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Gecikmiş')).toBeInTheDocument();
    expect(screen.getByText('Aşı')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'İşleme git' })).toHaveAttribute(
      'href',
      '/veteriner/islemler/r-1',
    );
  });
});
