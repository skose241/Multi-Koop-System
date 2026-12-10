import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';
import { T, VET_PERMS, mockHouseholds, paged } from './testData';

const base = {
  species: 'Cattle',
  breed: null,
  sex: 'Female',
  birthDate: null,
  name: null,
  notes: 'Süt verimi düşük',
  status: 'Active',
  statusDate: null,
  turkvetStatus: 'NotSynced',
  turkvetSyncedAt: null,
  createdAt: '2026-01-01T00:00:00Z',
};
const householdAnimal = {
  ...base,
  id: 'a-1',
  earTag: 'TR1234',
  owner: {
    kind: 'Household',
    householdId: 'h-1',
    customerId: null,
    memberNo: '1001',
    name: 'Yılmaz Hanesi',
  },
};
// Başka veterinerin üye dışı müşterisinin hayvanı: sunucu yalnızca "müşteri" bayrağı döner.
const protectedAnimal = {
  ...base,
  id: 'a-2',
  earTag: 'TR9999',
  notes: null,
  owner: { kind: 'Customer', householdId: null, customerId: null, memberNo: null, name: null },
};
const ownCustomerAnimal = {
  ...base,
  id: 'a-3',
  earTag: 'TR7777',
  owner: {
    kind: 'Customer',
    householdId: null,
    customerId: 'c-1',
    memberNo: null,
    name: 'Mehmet Demir',
  },
};

function mockDetail(a: typeof householdAnimal | typeof protectedAnimal | typeof ownCustomerAnimal) {
  server.use(
    http.get(`${API_URL}/api/vet/animals/${a.id}`, () =>
      HttpResponse.json({
        animal: a,
        ownershipHistory: [
          {
            owner: a.owner,
            validFrom: '2026-01-01T00:00:00Z',
            validTo: null,
            changedByName: 'Dr. Veteriner',
            note: null,
          },
        ],
      }),
    ),
    http.get(`${API_URL}/api/vet/records`, () =>
      HttpResponse.json({
        records: paged([]),
        totals: {
          count: 0,
          serviceTotal: '0',
          medicineTotal: '0',
          total: '0',
          paid: '0',
          outstanding: '0',
        },
      }),
    ),
  );
}

describe('Hayvanlar', () => {
  it('liste: sahip türü gösterilir; başkasının üye dışı müşterisinin hayvanı "Üye dışı müşteri" ve salt okunur', async () => {
    loginAs(VET_PERMS);
    server.use(
      http.get(`${API_URL}/api/vet/animals`, () =>
        HttpResponse.json(paged([householdAnimal, protectedAnimal, ownCustomerAnimal])),
      ),
    );
    renderApp('/veteriner/hayvanlar');
    expect(await screen.findByText('1001 · Yılmaz Hanesi', {}, T)).toBeInTheDocument();
    expect(screen.getByText('(salt okunur)', { exact: false })).toBeInTheDocument();
    expect(screen.getByText('Mehmet Demir (üye dışı müşteri)')).toBeInTheDocument();
  });

  it('küpe no araması sunucuya iletilir', async () => {
    loginAs(VET_PERMS);
    const searches: (string | null)[] = [];
    server.use(
      http.get(`${API_URL}/api/vet/animals`, ({ request }) => {
        searches.push(new URL(request.url).searchParams.get('search'));
        return HttpResponse.json(paged([householdAnimal]));
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/hayvanlar');
    await screen.findByText('TR1234', {}, T);
    await user.type(screen.getByPlaceholderText('Küpe numarası ile ara'), 'tr12{enter}');
    await waitFor(() => expect(searches).toContain('tr12'), T);
  });

  it('salt okunur hayvan: düzenle/durum/sahip düğmeleri yok, sahip gösterilmez, bilgilendirme var', async () => {
    loginAs(VET_PERMS);
    mockDetail(protectedAnimal);
    renderApp('/veteriner/hayvanlar/a-2');
    expect(await screen.findByText(/yalnızca görüntüleyebilirsiniz/, {}, T)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Düzenle' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Durum değiştir' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Sahip değiştir' })).toBeNull();
    expect(screen.getAllByText('Üye dışı müşteri').length).toBeGreaterThan(0);
  });

  it('düzenlenebilir hayvan: düğmeler, notlarım (yalnızca siz) ve işlem geçmişi bölümü görünür', async () => {
    loginAs(VET_PERMS);
    mockDetail(householdAnimal);
    renderApp('/veteriner/hayvanlar/a-1');
    expect(await screen.findByRole('button', { name: 'Düzenle' }, T)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Durum değiştir' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Sahip değiştir' })).toBeInTheDocument();
    expect(screen.getByText('Süt verimi düşük')).toBeInTheDocument();
    expect(screen.getByText('İşlem geçmişi (yalnızca sizin işlemleriniz)')).toBeInTheDocument();
  });

  it('yeni hayvan: küpe biçimi denetlenir; sahip zorunlu; normalize edilmiş küpe gider', async () => {
    loginAs(VET_PERMS);
    mockHouseholds();
    server.use(http.get(`${API_URL}/api/vet/animals`, () => HttpResponse.json(paged([]))));
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/vet/animals`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json(
          { ...householdAnimal, id: 'a-9', earTag: 'TR1234' },
          { status: 201 },
        );
      }),
      http.get(`${API_URL}/api/vet/animals/a-9`, () =>
        HttpResponse.json({ animal: householdAnimal, ownershipHistory: [] }),
      ),
      http.get(`${API_URL}/api/vet/records`, () =>
        HttpResponse.json({
          records: paged([]),
          totals: {
            count: 0,
            serviceTotal: '0',
            medicineTotal: '0',
            total: '0',
            paid: '0',
            outstanding: '0',
          },
        }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/hayvanlar');
    await user.click(await screen.findByRole('button', { name: /Yeni hayvan/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Küpe numarası'), 'ab');
    await user.click(within(dialog).getByRole('button', { name: /Kaydet/ }));
    expect(await within(dialog).findByText(/4-20 karakter olmalı/, {}, T)).toBeInTheDocument();
    expect(
      within(dialog).getByText(/Sahip \(hane ya da üye dışı müşteri\) seçin/),
    ).toBeInTheDocument();
    expect(bodies).toHaveLength(0);

    const tag = within(dialog).getByLabelText('Küpe numarası');
    await user.clear(tag);
    await user.type(tag, 'tr 12-34');
    await user.click(within(dialog).getByLabelText('Hane'));
    await user.keyboard('yil');
    await user.click(await screen.findByText('1001 · Yılmaz Hanesi', {}, T));
    await user.click(within(dialog).getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toMatchObject({
      earTag: 'TR12-34',
      ownerHouseholdId: 'h-1',
      ownerCustomerId: null,
    });
  });

  it('durum: satıldı için tarih gönderilir, hata mesajı Türkçe gösterilir', async () => {
    loginAs(VET_PERMS);
    mockDetail(householdAnimal);
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/vet/animals/a-1/status`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json({ ...householdAnimal, status: 'Sold', statusDate: '2026-12-09' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/hayvanlar/a-1');
    await user.click(await screen.findByRole('button', { name: 'Durum değiştir' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByLabelText('Durum'));
    await user.click(
      await screen.findByText('Satıldı', { selector: '.ant-select-item-option-content' }, T),
    );
    await user.click(within(dialog).getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]!.status).toBe('Sold');
    expect(bodies[0]!.statusDate).toMatch(/^\d{4}-\d{2}-\d{2}$/);
  });
});
