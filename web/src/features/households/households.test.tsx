import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';

const T = { timeout: 10000 };

const household = {
  id: 'h-1',
  memberNo: '1001',
  displayName: 'Yılmaz Hanesi',
  status: 'Active',
  notificationChannel: 'App',
  responsible: {
    personId: 'p-1',
    fullName: 'Ali Yılmaz',
    maskedNationalId: '100******46',
    phone: '+905550000000',
  },
};

function mockList() {
  server.use(
    http.get(`${API_URL}/api/households`, () =>
      HttpResponse.json({ items: [household], page: 1, pageSize: 20, totalCount: 1 }),
    ),
  );
}
function mockDetail() {
  server.use(
    http.get(`${API_URL}/api/households/h-1`, () =>
      HttpResponse.json({ household, responsibleHistory: [] }),
    ),
  );
}

describe('Hane listesi', () => {
  it('TC maskeli gösterilir; yazma izni yoksa "Yeni hane" görünmez', async () => {
    loginAs(['Households.View']);
    mockList();
    renderApp('/haneler');
    expect(await screen.findByText(/Ali Yılmaz \(100\*\*\*\*\*\*46\)/, {}, T)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Yeni hane/ })).not.toBeInTheDocument();
  });

  it('arama sorguya eklenir', async () => {
    loginAs(['Households.View']);
    const searches: (string | null)[] = [];
    server.use(
      http.get(`${API_URL}/api/households`, ({ request }) => {
        searches.push(new URL(request.url).searchParams.get('search'));
        return HttpResponse.json({ items: [household], page: 1, pageSize: 20, totalCount: 1 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/haneler');
    await screen.findByText('Yılmaz Hanesi', {}, T);
    await user.type(screen.getByPlaceholderText('Üye no veya ad ile ara'), 'yılmaz{enter}');
    await waitFor(() => expect(searches).toContain('yılmaz'));
  });
});

describe('Hane formu', () => {
  it('muhasebe yeni hane ekler; gövde sunucuya doğru gider', async () => {
    loginAs(['Households.View', 'Households.Manage']);
    mockList();
    mockDetail();
    let body: unknown;
    server.use(
      http.post(`${API_URL}/api/households`, async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({ id: 'h-1' }, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/haneler');
    await user.click(await screen.findByRole('button', { name: /Yeni hane/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Üye no'), '2002');
    await user.type(within(dialog).getByLabelText('Hane adı'), 'Demir Hanesi');
    await user.type(within(dialog).getByLabelText('Sorumlu adı soyadı'), 'Veli Demir');
    await user.type(within(dialog).getByLabelText('Sorumlu TC kimlik no'), '10000000146');
    await user.type(within(dialog).getByLabelText('Sorumlu telefon'), '05551112233');
    await user.click(within(dialog).getByRole('button', { name: 'Kaydet' }));
    await waitFor(() => expect(body).toBeDefined());
    expect(body).toEqual({
      memberNo: '2002',
      displayName: 'Demir Hanesi',
      notificationChannel: 'App',
      responsible: { fullName: 'Veli Demir', nationalId: '10000000146', phone: '05551112233' },
    });
    // Eklemeden sonra yeni hanenin detayına gidilir.
    expect(await screen.findByText(/Üye no: 1001/, {}, T)).toBeInTheDocument();
  });

  it('eksik alanlarda form gönderilmez', async () => {
    loginAs(['Households.View', 'Households.Manage']);
    mockList();
    let called = false;
    server.use(
      http.post(`${API_URL}/api/households`, () => {
        called = true;
        return HttpResponse.json({ id: 'x' }, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/haneler');
    await user.click(await screen.findByRole('button', { name: /Yeni hane/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Kaydet' }));
    expect(await within(dialog).findByText('Üye no zorunludur.')).toBeInTheDocument();
    expect(called).toBe(false);
  });

  it('409 çakışmada sunucu mesajını gösterir', async () => {
    loginAs(['Households.View', 'Households.Manage']);
    mockList();
    server.use(
      http.post(`${API_URL}/api/households`, () =>
        problem(409, 'conflict', { detail: 'Bu üye numarası zaten kayıtlı.' }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/haneler');
    await user.click(await screen.findByRole('button', { name: /Yeni hane/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Üye no'), '1001');
    await user.type(within(dialog).getByLabelText('Hane adı'), 'X');
    await user.type(within(dialog).getByLabelText('Sorumlu adı soyadı'), 'Y Z');
    await user.type(within(dialog).getByLabelText('Sorumlu TC kimlik no'), '10000000146');
    await user.type(within(dialog).getByLabelText('Sorumlu telefon'), '05551112233');
    await user.click(within(dialog).getByRole('button', { name: 'Kaydet' }));
    expect(
      await within(dialog).findByText('Bu üye numarası zaten kayıtlı.', {}, T),
    ).toBeInTheDocument();
  });
});

describe('Hane detayı', () => {
  it('izne göre işlem düğmeleri: yalnızca görme izni varsa yazma düğmesi yok', async () => {
    loginAs(['Households.View']);
    mockDetail();
    renderApp('/haneler/h-1');
    await screen.findByText(/Yılmaz Hanesi/, {}, T);
    expect(screen.queryByRole('button', { name: 'Düzenle' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Sorumluyu değiştir' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'OTP kotasını sıfırla' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Pasifleştir' })).not.toBeInTheDocument();
  });

  it('muhasebe OTP kotasını onay penceresinden sonra sıfırlar', async () => {
    loginAs(['Households.View', 'Households.Manage', 'Households.OtpQuota.Reset']);
    mockDetail();
    let resets = 0;
    server.use(
      http.post(`${API_URL}/api/households/h-1/otp-quota/reset`, () => {
        resets++;
        return HttpResponse.json({ householdId: 'h-1', resetAt: '2026-12-08T10:00:00Z' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/haneler/h-1');
    await user.click(await screen.findByRole('button', { name: 'OTP kotasını sıfırla' }, T));
    expect(resets).toBe(0);
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/kotası sıfırlanacak/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Kotayı sıfırla' }));
    await waitFor(() => expect(resets).toBe(1));
  });

  it('sorumlu değişiminde TC + telefon gönderilir', async () => {
    loginAs(['Households.View', 'Households.Manage']);
    mockDetail();
    let body: unknown;
    server.use(
      http.post(`${API_URL}/api/households/h-1/responsible`, async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({ id: 'h-1', existingNameKept: false });
      }),
    );
    const user = userEvent.setup();
    renderApp('/haneler/h-1');
    await user.click(await screen.findByRole('button', { name: 'Sorumluyu değiştir' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Adı soyadı'), 'Veli Demir');
    await user.type(within(dialog).getByLabelText('TC kimlik no'), '10000000146');
    await user.type(within(dialog).getByLabelText('Telefon'), '05551112233');
    await user.click(within(dialog).getByRole('button', { name: 'Sorumluyu değiştir' }));
    await waitFor(() => expect(body).toBeDefined());
    expect(body).toEqual({
      newResponsible: { fullName: 'Veli Demir', nationalId: '10000000146', phone: '05551112233' },
    });
  });
});
