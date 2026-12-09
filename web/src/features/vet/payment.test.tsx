import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';
import { T, UUID, VET_PERMS, mockHouseholds, paged, party, summary } from './testData';

type User = ReturnType<typeof userEvent.setup>;

const open = [
  summary({
    id: 'r-1',
    description: 'Aşı',
    performedAt: '2026-12-01T09:00:00Z',
    total: '100.00',
    outstanding: '100.00',
  }),
  summary({
    id: 'r-2',
    description: 'Tedavi',
    performedAt: '2026-12-03T09:00:00Z',
    total: '80.00',
    outstanding: '80.00',
  }),
];

function setup() {
  loginAs(VET_PERMS);
  mockHouseholds();
  server.use(
    http.get(`${API_URL}/api/vet/balances/detail`, () =>
      HttpResponse.json({
        balance: {
          customer: party,
          recordCount: 2,
          billed: '180.00',
          paid: '0.00',
          outstanding: '180.00',
          lastRecordAt: '2026-12-03T09:00:00Z',
          lastPaymentAt: null,
        },
        openRecords: open,
      }),
    ),
    http.get(`${API_URL}/api/vet/payments`, () =>
      HttpResponse.json({ payments: paged([]), totals: { count: 0, amount: '0' } }),
    ),
  );
}

const paymentResult = {
  payment: {
    id: 'p-1',
    customer: party,
    paidAt: '2026-12-09T09:00:00Z',
    amount: '100.00',
    method: 'Cash',
    note: null,
    isCancelled: false,
    cancelledAt: null,
    cancelReason: null,
    allocations: [
      {
        recordId: 'r-1',
        recordPerformedAt: '2026-12-01T09:00:00Z',
        recordDescription: 'Aşı',
        amount: '100.00',
      },
    ],
    createdAt: '2026-12-09T09:00:00Z',
  },
  alreadyExisted: false,
};

async function pickParty(user: User) {
  await user.click((await screen.findAllByLabelText('Hane', {}, T))[0]!);
  await user.keyboard('yil');
  await user.click(await screen.findByText('1001 · Yılmaz Hanesi', {}, T));
  await screen.findByText('Açık işlemler (en eskiden)', {}, T);
  await screen.findByText('Aşı', {}, T);
}

async function amount(user: User, text: string) {
  const input = screen.getByLabelText('Alınan tutar');
  await user.clear(input);
  await user.type(input, text);
}

describe('Ödeme al', () => {
  it('müşteri seçilince açık işlemler ve sunucu özeti listelenir', async () => {
    setup();
    const user = userEvent.setup();
    renderApp('/veteriner/odemeler');
    await pickParty(user);
    expect(screen.getByText('Tedavi')).toBeInTheDocument();
    expect(screen.getAllByText('180,00 TL').length).toBeGreaterThan(0);
  });

  it('otomatik dağıtım: allocations null gider, requestId hata sonrası aynı, başarıda yenilenir', async () => {
    setup();
    const bodies: Record<string, unknown>[] = [];
    let call = 0;
    server.use(
      http.post(`${API_URL}/api/vet/payments`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        call++;
        if (call === 1) return problem(409, 'vet_payment_exceeds_balance');
        return HttpResponse.json(paymentResult);
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/odemeler');
    await pickParty(user);
    await amount(user, '1.000');
    await user.click(screen.getByRole('button', { name: /Ödemeyi kaydet/ }));
    expect(
      await screen.findByText(/Fazla ödeme \(alacak bakiyesi\) kabul edilmez/, {}, T),
    ).toBeInTheDocument();
    await amount(user, '100');
    await user.click(screen.getByRole('button', { name: /Ödemeyi kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(2), T);
    expect(bodies[1]!.requestId).toBe(bodies[0]!.requestId);
    expect(bodies[0]!.requestId).toMatch(UUID);
    expect(bodies[0]!.amount).toBe('1000');
    expect(bodies[1]!.amount).toBe('100');
    expect(bodies[1]!.allocations).toBeNull();
    expect(bodies[1]!.householdId).toBe('h-1');
    expect(bodies[1]!.customerId).toBeNull();
    expect(bodies[1]!.method).toBe('Cash');
    expect(await screen.findByText('Ödeme kaydedildi.', {}, T)).toBeInTheDocument();
    // aynı müşteriye yeni ödeme: yeni kimlik
    await amount(user, '50');
    await user.click(screen.getByRole('button', { name: /Ödemeyi kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(3), T);
    expect(bodies[2]!.requestId).not.toBe(bodies[1]!.requestId);
  });

  it('elle dağıtım: toplam eşit değilse istek atılmaz; eşitse işlem bazında gider', async () => {
    setup();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/vet/payments`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json(paymentResult);
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/odemeler');
    await pickParty(user);
    await user.click(screen.getByLabelText('Elle (işlem bazında)'));
    await amount(user, '100');
    await user.type(await screen.findByLabelText(/Dağıtılacak.*Aşı/), '60');
    await user.type(screen.getByLabelText(/Dağıtılacak.*Tedavi/), '30');
    await user.click(screen.getByRole('button', { name: /Ödemeyi kaydet/ }));
    expect(
      await screen.findByText(
        'Dağıtılan toplam (90,00 TL) ödeme tutarına (100,00 TL) eşit olmalı.',
        {},
        T,
      ),
    ).toBeInTheDocument();
    expect(bodies).toHaveLength(0);

    // bir işleme kalan borçtan fazla
    const second = screen.getByLabelText(/Dağıtılacak.*Tedavi/);
    await user.clear(second);
    await user.type(second, '90');
    await user.clear(screen.getByLabelText(/Dağıtılacak.*Aşı/));
    await user.type(screen.getByLabelText(/Dağıtılacak.*Aşı/), '10');
    await user.click(screen.getByRole('button', { name: /Ödemeyi kaydet/ }));
    expect(await screen.findByText(/kalan borçtan fazla dağıtılamaz/, {}, T)).toBeInTheDocument();
    expect(bodies).toHaveLength(0);

    // doğru dağılım; "Tamamı" kalanı doldurur
    await user.click(screen.getByLabelText(/Kalanın tamamı.*Aşı/));
    expect(screen.getByLabelText(/Dağıtılacak.*Aşı/)).toHaveValue('100');
    await user.clear(screen.getByLabelText(/Dağıtılacak.*Tedavi/));
    await user.click(screen.getByRole('button', { name: /Ödemeyi kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]!.allocations).toEqual([{ recordId: 'r-1', amount: '100' }]);
  });

  it('geçersiz tutar alan hatası verir', async () => {
    setup();
    const user = userEvent.setup();
    renderApp('/veteriner/odemeler');
    await pickParty(user);
    await amount(user, '10,123');
    await user.click(screen.getByRole('button', { name: /Ödemeyi kaydet/ }));
    expect(
      await screen.findByText('En fazla 2 ondalık basamak girilebilir.', {}, T),
    ).toBeInTheDocument();
  });
});

describe('Ödeme: zaman ve çakışma', () => {
  afterEach(() => vi.useRealTimers());

  it('dokunulmamış ödeme zamanı ilk gönderimde sabitlenir, yeniden denemede aynı kalır', async () => {
    setup();
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-09T09:00:30Z'));
    const times: string[] = [];
    let call = 0;
    server.use(
      http.post(`${API_URL}/api/vet/payments`, async ({ request }) => {
        times.push(((await request.json()) as { paidAt: string }).paidAt);
        call++;
        return call === 1 ? problem(500, 'internal_error') : HttpResponse.json(paymentResult);
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/odemeler');
    await pickParty(user);
    await amount(user, '100');
    await user.click(screen.getByRole('button', { name: /Ödemeyi kaydet/ }));
    await waitFor(() => expect(times).toHaveLength(1), T);
    vi.setSystemTime(new Date('2026-12-09T09:40:30Z'));
    await user.click(await screen.findByRole('button', { name: /Ödemeyi kaydet/ }, T));
    await waitFor(() => expect(times).toHaveLength(2), T);
    expect(times).toEqual(['2026-12-09T09:00:00.000Z', '2026-12-09T09:00:00.000Z']);
  });

  it('409 client_id_conflict: mesaj + listeye bağlantı görünür, requestId yenilenir', async () => {
    setup();
    const ids: string[] = [];
    server.use(
      http.post(`${API_URL}/api/vet/payments`, async ({ request }) => {
        ids.push(((await request.json()) as { requestId: string }).requestId);
        return ids.length === 1
          ? problem(500, 'internal_error')
          : problem(409, 'client_id_conflict');
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/odemeler');
    await pickParty(user);
    await amount(user, '100');
    await user.click(screen.getByRole('button', { name: /Ödemeyi kaydet/ }));
    await waitFor(() => expect(ids).toHaveLength(1), T);
    await amount(user, '90'); // form değişti, aynı kimlikle gider -> sunucu 409
    await user.click(await screen.findByRole('button', { name: /Ödemeyi kaydet/ }, T));
    await waitFor(() => expect(ids).toHaveLength(2), T);
    expect(ids[1]).toBe(ids[0]);
    expect(
      await screen.findByText(/gönderim kimliği başka bir kayıtla kullanılmış/, {}, T),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Alınan ödemeler listesinde/ })).toHaveAttribute(
      'href',
      '#alinan-odemeler',
    );
    await user.click(await screen.findByRole('button', { name: /Ödemeyi kaydet/ }, T));
    await waitFor(() => expect(ids).toHaveLength(3), T);
    expect(ids[2]).not.toBe(ids[1]);
  });
});

describe('Ödeme iptali', () => {
  it('gerekçe zorunlu; iptal gövdesinde gerekçe gider', async () => {
    loginAs(VET_PERMS);
    const payment = { ...paymentResult.payment };
    server.use(
      http.get(`${API_URL}/api/vet/payments`, () =>
        HttpResponse.json({ payments: paged([payment]), totals: { count: 1, amount: '100.00' } }),
      ),
    );
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/vet/payments/p-1/cancel`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json({ ...payment, isCancelled: true });
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/odemeler');
    await user.click(await screen.findByRole('button', { name: 'İptal et' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Ödemeyi iptal et' }));
    expect(await within(dialog).findByText('Gerekçe zorunludur.', {}, T)).toBeInTheDocument();
    expect(bodies).toHaveLength(0);
    await user.type(within(dialog).getByRole('textbox'), 'Yanlış tutar girildi');
    await user.click(within(dialog).getByRole('button', { name: 'Ödemeyi iptal et' }));
    await waitFor(() => expect(bodies).toEqual([{ reason: 'Yanlış tutar girildi' }]), T);
  });
});
