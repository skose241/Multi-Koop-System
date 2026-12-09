import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';

const T = { timeout: 10000 };

const summary = (extra: Record<string, unknown> = {}) => ({
  id: 'rt-1',
  name: 'Merkez Güzergah',
  isActive: true,
  householdCount: 3,
  collectors: [{ userId: 'u-1', fullName: 'Mehmet Toplayıcı' }],
  ...extra,
});

const hh = (id: string, no: string, name: string, order: number) => ({
  householdId: id,
  memberNo: no,
  displayName: name,
  sortOrder: order,
  status: 'Active',
});

const detail = () => ({
  route: summary(),
  households: [
    hh('h-1', '1001', 'Yılmaz Hanesi', 1),
    hh('h-2', '1002', 'Kaya Hanesi', 2),
    hh('h-3', '1003', 'Demir Hanesi', 3),
  ],
});

function mockRoute(onPut: (body: Record<string, unknown>) => void) {
  server.use(
    http.get(`${API_URL}/api/milk/routes/rt-1`, () => HttpResponse.json(detail())),
    http.get(`${API_URL}/api/milk/collectors`, () =>
      HttpResponse.json([
        { userId: 'u-1', fullName: 'Mehmet Toplayıcı' },
        { userId: 'u-2', fullName: 'Veli Toplayıcı' },
      ]),
    ),
    http.get(`${API_URL}/api/milk/route-assignments`, () =>
      HttpResponse.json({
        items: [
          {
            householdId: 'h-9',
            memberNo: '1009',
            displayName: 'Çelik Hanesi',
            routeId: 'rt-2',
            routeName: 'Kuzey Güzergah',
            sortOrder: 4,
          },
          {
            householdId: 'h-8',
            memberNo: '1008',
            displayName: 'Atasoy Hanesi',
            routeId: null,
            routeName: null,
            sortOrder: null,
          },
        ],
        page: 1,
        pageSize: 20,
        totalCount: 2,
      }),
    ),
    http.put(`${API_URL}/api/milk/routes/rt-1/households`, async ({ request }) => {
      onPut((await request.json()) as Record<string, unknown>);
      return new HttpResponse(null, { status: 204 });
    }),
  );
}

describe('Güzergah yönetimi', () => {
  it('izni olmayan erişemez', async () => {
    loginAs(['Milk.Record.View']);
    renderApp('/sut/guzergahlar');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });

  it('güzergah listesi toplayıcı adlarını gösterir (TC/telefon yok)', async () => {
    loginAs(['Milk.Routes.Manage']);
    server.use(http.get(`${API_URL}/api/milk/routes`, () => HttpResponse.json([summary()])));
    renderApp('/sut/guzergahlar');
    expect(await screen.findByText('Merkez Güzergah', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Mehmet Toplayıcı')).toBeInTheDocument();
    expect(screen.getByText('Aktif')).toBeInTheDocument();
  });

  it('yukarı/aşağı ile sıralanır ve tam liste olarak kaydedilir', async () => {
    loginAs(['Milk.Routes.Manage']);
    const bodies: Record<string, unknown>[] = [];
    mockRoute((b) => bodies.push(b));
    const user = userEvent.setup();
    renderApp('/sut/guzergahlar/rt-1');
    await user.click(await screen.findByRole('button', { name: 'Demir Hanesi yukarı' }, T));
    await user.click(screen.getByRole('button', { name: 'Yılmaz Hanesi aşağı' }));
    // Sıra: Demir, Yılmaz, Kaya; sunucuya tam liste gider.
    await user.click(screen.getByRole('button', { name: /Sırayı ve haneleri kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toEqual({ householdIds: ['h-3', 'h-1', 'h-2'], moveFromOtherRoutes: false });
  });

  it('hane çıkarılabilir; değişiklik yoksa kaydet düğmesi kapalıdır', async () => {
    loginAs(['Milk.Routes.Manage']);
    const bodies: Record<string, unknown>[] = [];
    mockRoute((b) => bodies.push(b));
    const user = userEvent.setup();
    renderApp('/sut/guzergahlar/rt-1');
    const save = await screen.findByRole('button', { name: /Sırayı ve haneleri kaydet/ }, T);
    expect(save).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Kaya Hanesi çıkar' }));
    expect(save).toBeEnabled();
    await user.click(save);
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toEqual({ householdIds: ['h-1', 'h-3'], moveFromOtherRoutes: false });
  });

  it('başka güzergahtaki hane eklenirse taşıma onayı sorulur ve moveFromOtherRoutes true gider', async () => {
    loginAs(['Milk.Routes.Manage']);
    const bodies: Record<string, unknown>[] = [];
    mockRoute((b) => bodies.push(b));
    const user = userEvent.setup();
    renderApp('/sut/guzergahlar/rt-1');
    await user.click(await screen.findByLabelText('Hane ekle', {}, T));
    await user.keyboard('çelik');
    await user.click(
      await screen.findByText(/1009 · Çelik Hanesi \(şu an: Kuzey Güzergah\)/, {}, T),
    );
    expect(screen.getByText('Taşınacak: Kuzey Güzergah')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: /Sırayı ve haneleri kaydet/ }));
    const dialog = await screen.findByRole('dialog', {}, T);
    expect(
      within(dialog).getAllByText('Haneler diğer güzergahtan taşınsın mı?').length,
    ).toBeGreaterThan(0);
    // Vazgeçilirse istek gitmez.
    await user.click(within(dialog).getByRole('button', { name: 'Vazgeç' }));
    expect(bodies).toHaveLength(0);

    await user.click(screen.getByRole('button', { name: /Sırayı ve haneleri kaydet/ }));
    const dialog2 = (await screen.findAllByRole('dialog', {}, T)).at(-1)!;
    await user.click(within(dialog2).getByRole('button', { name: 'Taşı ve kaydet' }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toEqual({
      householdIds: ['h-1', 'h-2', 'h-3', 'h-9'],
      moveFromOtherRoutes: true,
    });
  });

  it('atanmamış hane onaysız eklenir', async () => {
    loginAs(['Milk.Routes.Manage']);
    const bodies: Record<string, unknown>[] = [];
    mockRoute((b) => bodies.push(b));
    const user = userEvent.setup();
    renderApp('/sut/guzergahlar/rt-1');
    await user.click(await screen.findByLabelText('Hane ekle', {}, T));
    await user.keyboard('atasoy');
    await user.click(await screen.findByText('1008 · Atasoy Hanesi', {}, T));
    await user.click(screen.getByRole('button', { name: /Sırayı ve haneleri kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toEqual({
      householdIds: ['h-1', 'h-2', 'h-3', 'h-8'],
      moveFromOtherRoutes: false,
    });
  });
});

describe('Güzergah detayı: kaydedilmemiş düzenleme', () => {
  function mockChangingRoute(onPut: (b: Record<string, unknown>) => void) {
    let changed = false;
    mockRoute(onPut);
    server.use(
      http.get(`${API_URL}/api/milk/routes/rt-1`, () =>
        HttpResponse.json(
          changed
            ? {
                route: summary(),
                households: [
                  hh('h-3', '1003', 'Demir Hanesi', 1),
                  hh('h-1', '1001', 'Yılmaz Hanesi', 2),
                  hh('h-2', '1002', 'Kaya Hanesi', 3),
                ],
              }
            : detail(),
        ),
      ),
      http.put(`${API_URL}/api/milk/routes/rt-1`, () => {
        changed = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
  }

  async function editAndTriggerRefetch(user: ReturnType<typeof userEvent.setup>) {
    await user.click(await screen.findByRole('button', { name: 'Kaya Hanesi çıkar' }, T));
    await user.click(screen.getByRole('switch', { name: 'Aktif' }));
    await user.click(screen.getByRole('button', { name: /Bilgileri kaydet/ }));
  }

  it('sunucu verisi değişse de yerel düzenleme silinmez; çakışma uyarısı çıkar, "Yine de kaydet" yerel listeyi yazar', async () => {
    loginAs(['Milk.Routes.Manage']);
    const bodies: Record<string, unknown>[] = [];
    mockChangingRoute((b) => bodies.push(b));
    const user = userEvent.setup();
    renderApp('/sut/guzergahlar/rt-1');
    await editAndTriggerRefetch(user);
    expect(
      await screen.findByText('Güzergah başka biri tarafından değiştirildi.', {}, T),
    ).toBeInTheDocument();
    // Yerel düzenleme (Kaya çıkarılmış) korunur.
    expect(screen.queryByRole('button', { name: 'Kaya Hanesi çıkar' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Yine de kaydet' }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toEqual({ householdIds: ['h-1', 'h-3'], moveFromOtherRoutes: false });
    await waitFor(
      () =>
        expect(
          screen.queryByText('Güzergah başka biri tarafından değiştirildi.'),
        ).not.toBeInTheDocument(),
      T,
    );
  });

  it('"Yenile" yerel düzenlemeyi atıp sunucu verisini yükler', async () => {
    loginAs(['Milk.Routes.Manage']);
    mockChangingRoute(() => {});
    const user = userEvent.setup();
    renderApp('/sut/guzergahlar/rt-1');
    await editAndTriggerRefetch(user);
    await user.click(await screen.findByRole('button', { name: 'Yenile' }, T));
    expect(await screen.findByRole('button', { name: 'Kaya Hanesi çıkar' }, T)).toBeInTheDocument();
    expect(
      screen.queryByText('Güzergah başka biri tarafından değiştirildi.'),
    ).not.toBeInTheDocument();
  });

  it('kaydetmeden sayfadan ayrılırken uyarır; "Kal" ile sayfada kalınır', async () => {
    loginAs(['Milk.Routes.Manage']);
    mockRoute(() => {});
    server.use(http.get(`${API_URL}/api/milk/routes`, () => HttpResponse.json([summary()])));
    const user = userEvent.setup();
    renderApp('/sut/guzergahlar/rt-1');
    await user.click(await screen.findByRole('button', { name: 'Kaya Hanesi çıkar' }, T));
    await user.click(screen.getByRole('link', { name: '← Güzergahlar' }));
    const dialog = await screen.findByRole('dialog', {}, T);
    expect(within(dialog).getAllByText('Kaydedilmemiş değişiklikler var').length).toBeGreaterThan(
      0,
    );
    await user.click(within(dialog).getByRole('button', { name: 'Kal' }));
    expect(screen.getByRole('button', { name: /Sırayı ve haneleri kaydet/ })).toBeEnabled();
  });
});
