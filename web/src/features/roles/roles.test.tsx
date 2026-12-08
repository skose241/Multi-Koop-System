import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';

const T = { timeout: 10000 };

const permissions = [
  {
    code: 'Households.View',
    name: 'Tüm hane bilgilerini görme',
    group: 'Haneler',
    isFinancial: false,
    scope: 'All',
  },
  {
    code: 'Ledger.View',
    name: 'Cari hesap dökümünü görme',
    group: 'Cari',
    isFinancial: true,
    scope: 'All',
  },
];
const roles = [
  {
    id: 'r-muh',
    name: 'Muhasebe',
    isSystem: true,
    forbidsFinancialPermissions: false,
    isFinancial: true,
    permissions: ['Households.View', 'Ledger.View'],
  },
  {
    id: 'r-ss',
    name: 'Sistem sahibi',
    isSystem: true,
    forbidsFinancialPermissions: true,
    isFinancial: false,
    permissions: ['Households.View'],
  },
  {
    id: 'r-depo',
    name: 'Depocu',
    isSystem: true,
    forbidsFinancialPermissions: false,
    isFinancial: false,
    permissions: [],
  },
];

function mockCatalog() {
  server.use(
    http.get(`${API_URL}/api/roles`, () => HttpResponse.json(roles)),
    http.get(`${API_URL}/api/permissions`, () => HttpResponse.json(permissions)),
  );
}

async function openRole(user: ReturnType<typeof userEvent.setup>, roleName: string) {
  const row = (await screen.findByText(roleName, {}, T)).closest('tr')!;
  await user.click(within(row).getByRole('button', { name: 'İzinleri düzenle' }));
  return screen.findByRole('dialog');
}

describe('Rol izin paketi düzenleme kısıtları', () => {
  it('sistem sahibi (Roles.Manage): mali izin kutuları kilitli, mali olmayanlar düzenlenebilir', async () => {
    loginAs(['Roles.Manage']);
    mockCatalog();
    const user = userEvent.setup();
    renderApp('/roller');
    const dialog = await openRole(user, 'Muhasebe');
    expect(
      await within(dialog).findByRole('checkbox', { name: /Cari hesap dökümünü görme/ }, T),
    ).toBeDisabled();
    expect(
      within(dialog).getByRole('checkbox', { name: /Tüm hane bilgilerini görme/ }),
    ).toBeEnabled();
  });

  it('yönetim kurulu (mali izin yetkisi): yalnızca mali izinler düzenlenebilir', async () => {
    loginAs(['Roles.FinancialPermissions.Manage']);
    mockCatalog();
    const user = userEvent.setup();
    renderApp('/roller');
    const dialog = await openRole(user, 'Muhasebe');
    expect(
      await within(dialog).findByRole('checkbox', { name: /Cari hesap dökümünü görme/ }, T),
    ).toBeEnabled();
    expect(
      within(dialog).getByRole('checkbox', { name: /Tüm hane bilgilerini görme/ }),
    ).toBeDisabled();
  });

  it('sistem sahibi rolünde mali izin kutusu YK için bile kilitli', async () => {
    loginAs(['Roles.FinancialPermissions.Manage', 'Roles.Manage']);
    mockCatalog();
    const user = userEvent.setup();
    renderApp('/roller');
    const dialog = await openRole(user, 'Sistem sahibi');
    expect(
      await within(dialog).findByRole('checkbox', { name: /Cari hesap dökümünü görme/ }, T),
    ).toBeDisabled();
  });

  it('kaydederken kilitli (değiştirilemeyen) izinler paket içinde korunur', async () => {
    loginAs(['Roles.Manage']);
    mockCatalog();
    let body: { permissions: string[] } | undefined;
    server.use(
      http.put(`${API_URL}/api/roles/r-muh/permissions`, async ({ request }) => {
        body = (await request.json()) as { permissions: string[] };
        return HttpResponse.json({ id: 'r-muh' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/roller');
    const dialog = await openRole(user, 'Muhasebe');
    await user.click(
      await within(dialog).findByRole('checkbox', { name: /Tüm hane bilgilerini görme/ }, T),
    );
    await user.click(within(dialog).getByRole('button', { name: 'Kaydet' }));
    await waitFor(() => expect(body).toBeDefined());
    expect(body!.permissions).toEqual(['Ledger.View']);
  });

  it('sunucu 403 verirse mesajı gösterir', async () => {
    loginAs(['Roles.Manage']);
    mockCatalog();
    server.use(
      http.put(`${API_URL}/api/roles/r-depo/permissions`, () =>
        problem(403, 'forbidden', { detail: 'Sistem sahibi rolüne bu izin eklenemez.' }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/roller');
    const dialog = await openRole(user, 'Depocu');
    await user.click(
      await within(dialog).findByRole('checkbox', { name: /Tüm hane bilgilerini görme/ }, T),
    );
    await user.click(within(dialog).getByRole('button', { name: 'Kaydet' }));
    expect(
      await within(dialog).findByText('Sistem sahibi rolüne bu izin eklenemez.', {}, T),
    ).toBeInTheDocument();
  });
});

describe('Sistem sahibi rolünün zorunlu izinleri', () => {
  it('kullanıcı ve rol yönetimi izinleri SS rolünde kilitli ve işaretli', async () => {
    loginAs(['Roles.Manage']);
    server.use(
      http.get(`${API_URL}/api/roles`, () =>
        HttpResponse.json([
          {
            id: 'r-ss',
            name: 'Sistem sahibi',
            isSystem: true,
            forbidsFinancialPermissions: true,
            isFinancial: false,
            permissions: ['Users.Manage', 'Roles.Manage', 'Households.View'],
          },
        ]),
      ),
      http.get(`${API_URL}/api/permissions`, () =>
        HttpResponse.json([
          {
            code: 'Users.Manage',
            name: 'Kullanıcı yönetimi',
            group: 'Yönetim',
            isFinancial: false,
            scope: 'All',
          },
          {
            code: 'Roles.Manage',
            name: 'Rol yönetimi',
            group: 'Yönetim',
            isFinancial: false,
            scope: 'All',
          },
          {
            code: 'Households.View',
            name: 'Tüm hane bilgilerini görme',
            group: 'Haneler',
            isFinancial: false,
            scope: 'All',
          },
        ]),
      ),
    );
    const user = userEvent.setup();
    renderApp('/roller');
    const dialog = await openRole(user, 'Sistem sahibi');
    const users = await within(dialog).findByRole('checkbox', { name: /Kullanıcı yönetimi/ }, T);
    expect(users).toBeDisabled();
    expect(users).toBeChecked();
    expect(within(dialog).getByRole('checkbox', { name: /Rol yönetimi/ })).toBeDisabled();
    expect(
      within(dialog).getByRole('checkbox', { name: /Tüm hane bilgilerini görme/ }),
    ).toBeEnabled();
  });
});

describe('Kullanıcıya rol atama kısıtları', () => {
  const users = (userRoles: typeof roles) => ({
    items: [
      {
        id: 'u-2',
        personId: 'p-2',
        fullName: 'Ayşe Personel',
        maskedNationalId: '200******12',
        phone: null,
        status: 'Active',
        householdMemberNo: null,
        roles: userRoles,
      },
    ],
    page: 1,
    pageSize: 20,
    totalCount: 1,
  });

  async function openUserRoles(user: ReturnType<typeof userEvent.setup>) {
    await user.click(await screen.findByRole('button', { name: 'Roller' }, T));
    return screen.findByRole('dialog');
  }

  it('sistem sahibi mali rol atayamaz (kutu kilitli), mali olmayan rol atar', async () => {
    loginAs(['Users.Manage']);
    mockCatalog();
    let assigned: string | null = null;
    server.use(
      http.get(`${API_URL}/api/users`, () => HttpResponse.json(users([]))),
      http.post(`${API_URL}/api/users/u-2/roles/:roleId`, ({ params }) => {
        assigned = params.roleId as string;
        return HttpResponse.json({ id: 'u-2' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/kullanicilar');
    const dialog = await openUserRoles(user);
    expect(await within(dialog).findByRole('checkbox', { name: /Muhasebe/ }, T)).toBeDisabled();
    await user.click(within(dialog).getByRole('checkbox', { name: /Depocu/ }));
    await waitFor(() => expect(assigned).toBe('r-depo'));
  });

  it('yönetim kurulu mali rol atar; sistem sahibi rolü olan kullanıcıya atayamaz', async () => {
    loginAs(['Users.FinancialRoles.Manage']);
    mockCatalog();
    server.use(http.get(`${API_URL}/api/users`, () => HttpResponse.json(users([roles[1]!]))));
    const user = userEvent.setup();
    renderApp('/kullanicilar');
    const dialog = await openUserRoles(user);
    expect(await within(dialog).findByRole('checkbox', { name: /Muhasebe/ }, T)).toBeDisabled();
    expect(within(dialog).getByRole('checkbox', { name: /Depocu/ })).toBeDisabled();
  });

  it('yönetim kurulu SS olmayan kullanıcıya mali rol atayabilir', async () => {
    loginAs(['Users.FinancialRoles.Manage']);
    mockCatalog();
    server.use(http.get(`${API_URL}/api/users`, () => HttpResponse.json(users([]))));
    const user = userEvent.setup();
    renderApp('/kullanicilar');
    const dialog = await openUserRoles(user);
    expect(await within(dialog).findByRole('checkbox', { name: /Muhasebe/ }, T)).toBeEnabled();
  });
});
