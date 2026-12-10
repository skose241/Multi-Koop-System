import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';
import { T, VET_PERMS, detail, mockAnimals, mockPriceItems } from './testData';

const withPayment = () =>
  detail(
    {
      payments: [
        {
          paymentId: 'p-1',
          paidAt: '2026-12-02T09:00:00Z',
          method: 'Cash',
          amount: '100.00',
          isCancelled: false,
        },
      ],
      revisions: [
        {
          revision: 1,
          changedAt: '2026-12-02T10:00:00Z',
          oldTotal: '250.00',
          newTotal: '300.00',
          reason: 'Miktar yanlıştı',
          changedByName: 'Dr. Veteriner',
          oldContent: {},
          newContent: {},
        },
      ],
    },
    { paidAmount: '100.00', outstanding: '200.00', paymentStatus: 'Partial', revision: 1 },
  );

function setup(d = withPayment()) {
  loginAs(VET_PERMS);
  mockPriceItems();
  mockAnimals();
  server.use(http.get(`${API_URL}/api/vet/records/r-1`, () => HttpResponse.json(d)));
}

describe('İşlem ayrıntısı', () => {
  it('kalemler, ödeme dağılımı, düzeltme geçmişi ve iç not (çiftçi görmez) gösterilir', async () => {
    setup();
    renderApp('/veteriner/islemler/r-1');
    expect(await screen.findByText('Aşı yapıldı', {}, T)).toBeInTheDocument();
    expect(screen.getByText('İç not (çiftçi görmez)')).toBeInTheDocument();
    expect(screen.getByText('Sahibi geç ödeyebilir')).toBeInTheDocument();
    expect(screen.getByText('Muayene')).toBeInTheDocument();
    expect(screen.getByText('Miktar yanlıştı')).toBeInTheDocument();
    expect(screen.getByText('Dr. Veteriner')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Ödemeyi iptal et' })).toBeInTheDocument();
  });

  it('düzeltme: tutar ödenenin altına inerse Türkçe hata gösterilir; gerekçe zorunlu', async () => {
    setup();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.put(`${API_URL}/api/vet/records/r-1`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return problem(409, 'vet_record_has_payments');
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/r-1');
    await user.click(await screen.findByRole('button', { name: 'Düzelt' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Düzeltmeyi kaydet' }));
    expect(
      await within(dialog).findByText('Düzeltme gerekçesi zorunludur.', {}, T),
    ).toBeInTheDocument();
    expect(bodies).toHaveLength(0);

    const qty = within(dialog).getByLabelText('Miktar (satır 1)');
    await user.clear(qty);
    await user.type(qty, '0,5');
    await user.type(within(dialog).getByLabelText('Düzeltme gerekçesi'), 'Miktar hatalı');
    await user.click(within(dialog).getByRole('button', { name: 'Düzeltmeyi kaydet' }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(
      await within(dialog).findByText(/önce ilgili ödemeyi iptal edin/, {}, T),
    ).toBeInTheDocument();
    const b = bodies[0]!;
    expect(b.reason).toBe('Miktar hatalı');
    expect(b.lines).toEqual([
      {
        lineId: 'l-1',
        priceItemId: null,
        kind: null,
        name: null,
        unit: null,
        quantity: '0.5',
        unitPrice: '150',
      },
    ]);
    expect(b.description).toBe('Aşı yapıldı');
    expect(b.internalNote).toBe('Sahibi geç ödeyebilir');
  });

  it('iptal: ödemesi olan işlemin iptali Türkçe açıklamayla reddedilir; açıklama önceden verilir', async () => {
    setup();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/vet/records/r-1/cancel`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return problem(409, 'vet_record_has_payments');
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/r-1');
    await user.click(await screen.findByRole('button', { name: 'İşlemi iptal et' }, T));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/Ödemesi olan işlem iptal edilemez/)).toBeInTheDocument();
    await user.type(within(dialog).getByRole('textbox'), 'Yanlış müşteri');
    await user.click(within(dialog).getByRole('button', { name: 'İşlemi iptal et' }));
    await waitFor(() => expect(bodies).toEqual([{ reason: 'Yanlış müşteri' }]), T);
    expect(
      await within(dialog).findByText(
        /Bu işleme ödeme dağıtılmış.*önce ilgili ödemeyi iptal edin/,
        {},
        T,
      ),
    ).toBeInTheDocument();
  });

  it('iptal edilmiş işlemde düzelt/iptal düğmeleri yoktur; gerekçe gösterilir', async () => {
    setup(
      detail(
        { cancelledAt: '2026-12-02T10:00:00Z', cancelReason: 'Yanlış müşteri' },
        { status: 'Cancelled' },
      ),
    );
    renderApp('/veteriner/islemler/r-1');
    expect(await screen.findByText(/Gerekçe: Yanlış müşteri/, {}, T)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Düzelt' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'İşlemi iptal et' })).toBeNull();
  });

  it('düzeltme izni yoksa (yalnızca görme) düğmeler görünmez', async () => {
    loginAs(['Vet.Records.View']);
    server.use(http.get(`${API_URL}/api/vet/records/r-1`, () => HttpResponse.json(withPayment())));
    renderApp('/veteriner/islemler/r-1');
    await screen.findByText('Aşı yapıldı', {}, T);
    expect(screen.queryByRole('button', { name: 'Düzelt' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Ödemeyi iptal et' })).toBeNull();
  });
});

describe('Düzeltmede işlem zamanı', () => {
  it('saat alanı değişmediyse kayıtlı ISO değeri saniyesiyle aynen gönderilir', async () => {
    setup(detail({}, { performedAt: '2026-12-01T09:00:07Z' }));
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.put(`${API_URL}/api/vet/records/r-1`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json(detail());
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/r-1');
    await user.click(await screen.findByRole('button', { name: 'Düzelt' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Düzeltme gerekçesi'), 'Not düzeltildi');
    await user.click(within(dialog).getByRole('button', { name: /Düzeltmeyi kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]!.performedAt).toBe('2026-12-01T09:00:07Z');
  });
});
