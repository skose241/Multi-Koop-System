import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';
import { FARMER_PERMS, T, paged } from './testData';

const animal = {
  id: 'a-1',
  earTag: 'TR1234',
  species: 'Cattle',
  breed: 'Holstein',
  sex: 'Female',
  birthDate: '2022-03-01',
  name: 'Sarıkız',
  notes: null,
  status: 'Active',
  statusDate: null,
  owner: {
    kind: 'Household',
    householdId: 'h-own',
    customerId: null,
    memberNo: '1001',
    name: 'Yılmaz Hanesi',
  },
  turkvetStatus: 'NotSynced',
  turkvetSyncedAt: null,
  createdAt: '2026-01-01T00:00:00Z',
};

const myRecord = {
  id: 'r-1',
  performedAt: '2026-12-01T09:00:00Z',
  veterinarianName: 'Dr. Veteriner',
  description: 'Mastitis tedavisi',
  lines: [
    {
      kind: 'Service',
      name: 'Muayene',
      unit: 'Service',
      quantity: '1.000',
      unitPrice: '150.0000',
      amount: '150.00',
    },
    {
      kind: 'Medicine',
      name: 'Antibiyotik',
      unit: 'Package',
      quantity: '2.000',
      unitPrice: '80.0000',
      amount: '160.00',
    },
  ],
  animals: [{ id: 'a-1', earTag: 'TR1234' }],
  total: '310.00',
  paidAmount: '100.00',
  outstanding: '210.00',
  paymentStatus: 'Partial',
  nextCheckDate: '2026-12-20',
  nextCheckKind: 'Checkup',
};

describe('Çiftçi: Hayvanlarım', () => {
  it('hayvan listesi gösterilir; veteriner notu/iç not alanı yoktur', async () => {
    loginAs(FARMER_PERMS);
    server.use(http.get(`${API_URL}/api/vet/my/animals`, () => HttpResponse.json(paged([animal]))));
    renderApp('/hayvanlarim');
    expect(await screen.findByRole('link', { name: 'TR1234' }, T)).toHaveAttribute(
      'href',
      '/hayvanlarim/a-1',
    );
    expect(screen.getByText('Sarıkız')).toBeInTheDocument();
    expect(screen.queryByText(/Notlarım/)).toBeNull();
  });

  it('hayvan ayrıntısı: işlem geçmişi ve "Önceki sahiplik dönemi" (tutar/ödeme yok, açıklama null olabilir)', async () => {
    loginAs(FARMER_PERMS);
    server.use(
      http.get(`${API_URL}/api/vet/my/animals/a-1`, () =>
        HttpResponse.json({
          animal,
          records: [myRecord],
          previousHistory: [
            {
              performedAt: '2026-05-10T08:00:00Z',
              description: null,
              medicines: [{ name: 'Penisilin', unit: 'Ml', quantity: '5.000' }],
            },
            {
              performedAt: '2026-04-01T08:00:00Z',
              description: 'Aşı yapıldı',
              medicines: [],
            },
          ],
        }),
      ),
    );
    renderApp('/hayvanlarim/a-1');
    expect(await screen.findByText('Mastitis tedavisi', {}, T)).toBeInTheDocument();
    // kendi işlemi: tutar ve ödeme durumu görünür
    expect(screen.getByText('310,00 TL')).toBeInTheDocument();
    expect(screen.getByText('Kısmen ödendi')).toBeInTheDocument();
    expect(screen.getByText('Antibiyotik (2 Paket)')).toBeInTheDocument();
    // önceki sahiplik dönemi
    const card = screen
      .getByText('Önceki sahiplik dönemi', { selector: '.ant-card-head-title' })
      .closest('.ant-card') as HTMLElement;
    expect(within(card).getByText('Penisilin (5 ml)')).toBeInTheDocument();
    expect(within(card).getByText('Aşı yapıldı')).toBeInTheDocument();
    expect(within(card).getAllByText('Önceki sahiplik dönemi').length).toBeGreaterThan(1); // başlık + satır etiketi
    const table = card.querySelector('table') as HTMLElement;
    expect(within(table).queryByText(/TL/)).toBeNull();
    expect(within(table).queryByText(/Ödeme|Kalan|Tutar/)).toBeNull();
    // açıklaması olmayan satırda "-"
    expect(within(card).getAllByText('-').length).toBeGreaterThan(0);
  });

  it('iç not ve ödeme yöntemi hiçbir çiftçi ekranında gösterilmez', async () => {
    loginAs(FARMER_PERMS);
    server.use(
      http.get(`${API_URL}/api/vet/my/records`, () => HttpResponse.json(paged([myRecord]))),
    );
    renderApp('/hayvanlarim?sekme=islemler');
    expect(await screen.findByText('Mastitis tedavisi', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Dr. Veteriner')).toBeInTheDocument();
    expect(screen.getByText('210,00 TL')).toBeInTheDocument();
    expect(screen.queryByText(/İç not/)).toBeNull();
    expect(screen.queryByText(/Ödeme şekli|Ödeme yöntemi|Nakit|Havale/)).toBeNull();
    // satır genişletilince kalemler görünür
    await userEvent
      .setup()
      .click(screen.getByRole('button', { name: /Expand row|Satırı genişlet/i }));
    expect(await screen.findByText('Muayene', {}, T)).toBeInTheDocument();
  });

  it('yaklaşan kontroller sekmesi bildirim bağlantısıyla açılır', async () => {
    loginAs(FARMER_PERMS);
    server.use(
      http.get(`${API_URL}/api/vet/my/upcoming-checks`, () =>
        HttpResponse.json([
          {
            recordId: 'r-1',
            checkDate: '2026-12-20',
            checkKind: 'NextDose',
            animals: [{ id: 'a-1', earTag: 'TR1234' }],
            veterinarianName: 'Dr. Veteriner',
          },
        ]),
      ),
    );
    renderApp('/hayvanlarim?sekme=kontroller');
    expect(await screen.findByText('20.12.2026', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Sonraki doz')).toBeInTheDocument();
    expect(screen.getByText('TR1234')).toBeInTheDocument();
  });

  it('yalnızca hayvan izni olan çiftçide işlem sekmeleri görünmez', async () => {
    loginAs(['Vet.Animals.View.Own']);
    server.use(http.get(`${API_URL}/api/vet/my/animals`, () => HttpResponse.json(paged([animal]))));
    renderApp('/hayvanlarim');
    await screen.findByRole('link', { name: 'TR1234' }, T);
    expect(screen.queryByRole('tab', { name: 'Veteriner işlemlerim' })).toBeNull();
    expect(screen.queryByRole('tab', { name: 'Yaklaşan kontroller' })).toBeNull();
  });
});

describe('Bildirim: veteriner kontrolü', () => {
  const body = () =>
    HttpResponse.json({
      items: [
        {
          id: 'n-1',
          type: 'vet.reminder',
          title: 'Veteriner kontrolü',
          body: 'Yarın veteriner kontrolünüz var.',
          createdAt: '2026-12-09T05:00:00Z',
          isRead: false,
        },
      ],
      page: 1,
      pageSize: 20,
      totalCount: 1,
      unreadCount: 1,
    });

  it('etiket ve yaklaşan kontroller bağlantısı gösterilir', async () => {
    loginAs(FARMER_PERMS);
    server.use(http.get(`${API_URL}/api/notifications`, body));
    renderApp('/bildirimler');
    expect(await screen.findByText('Yarın veteriner kontrolünüz var.', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Veteriner kontrolü', { selector: '.ant-tag' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Yaklaşan kontrollere git' })).toHaveAttribute(
      'href',
      '/hayvanlarim?sekme=kontroller',
    );
  });

  it('izin yoksa bağlantı gösterilmez', async () => {
    loginAs([]);
    server.use(http.get(`${API_URL}/api/notifications`, body));
    renderApp('/bildirimler');
    await screen.findByText('Yarın veteriner kontrolünüz var.', {}, T);
    expect(screen.queryByRole('link', { name: 'Yaklaşan kontrollere git' })).toBeNull();
  });
});
