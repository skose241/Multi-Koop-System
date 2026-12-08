import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';

const T = { timeout: 10000 };

const log = (id: string, extra: Record<string, unknown> = {}) => ({
  id,
  occurredAt: '2026-12-07T09:30:00Z',
  actorUserId: 'u-1',
  actorName: 'Ayşe Muhasebe',
  onBehalfOfHouseholdId: 'h-1',
  operation: 'ChangeResponsibleCommand',
  operationLabel: 'Hane sorumlusu değiştirme',
  onBehalfOfHouseholdMemberNo: '1001',
  onBehalfOfHouseholdName: 'Yılmaz Hanesi',
  success: true,
  errorCode: null,
  isSelfApproval: false,
  note: null,
  details: null,
  targetUserName: null,
  changes: [],
  ...extra,
});

describe('İşlem kayıtları', () => {
  it('listeler ve "kendi talebini onayladı" filtresini sunucuya iletir', async () => {
    loginAs(['Audit.View', 'Households.View']);
    const queries: string[] = [];
    server.use(
      http.get(`${API_URL}/api/audit-logs/operations`, () =>
        HttpResponse.json([
          { code: 'ChangeResponsibleCommand', label: 'Hane sorumlusu değiştirme' },
        ]),
      ),
    );
    server.use(
      http.get(`${API_URL}/api/audit-logs`, ({ request }) => {
        queries.push(new URL(request.url).search);
        const only = new URL(request.url).searchParams.get('selfApprovalOnly') === 'true';
        return HttpResponse.json({
          items: [only ? log('2', { isSelfApproval: true }) : log('1')],
          page: 1,
          pageSize: 20,
          totalCount: 1,
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/islem-kayitlari');
    expect(await screen.findByText('Hane sorumlusu değiştirme', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Ayşe Muhasebe')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: '1001 Yılmaz Hanesi' })).toBeInTheDocument();
    await user.click(screen.getByRole('switch'));
    expect(
      await screen.findByText('Kendi talebini onayladı', { selector: '.ant-tag' }, T),
    ).toBeInTheDocument();
    await waitFor(() =>
      expect(queries.some((q) => q.includes('selfApprovalOnly=true'))).toBe(true),
    );
  });
});

describe('Bildirimler sayfası', () => {
  it('okunmamış bildirimi okundu işaretler', async () => {
    loginAs([]);
    let marked: string | null = null;
    server.use(
      http.get(`${API_URL}/api/notifications`, () =>
        HttpResponse.json({
          items: [
            {
              id: 'n1',
              type: 't',
              title: 'Avans onaylandı',
              body: 'Detay',
              createdAt: '2026-12-01T10:00:00Z',
              isRead: false,
            },
          ],
          page: 1,
          pageSize: 20,
          totalCount: 1,
          unreadCount: 1,
        }),
      ),
      http.post(`${API_URL}/api/notifications/:id/read`, ({ params }) => {
        marked = params.id as string;
        return HttpResponse.json({ markedCount: 1 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/bildirimler');
    await user.click(await screen.findByRole('button', { name: 'Okundu işaretle' }, T));
    await waitFor(() => expect(marked).toBe('n1'));
  });
});

describe('İşlem kayıtları sunucu süzgeçleri', () => {
  it('işlem türü seçeneklerini uçtan doldurur ve işlem türünü sunucuya iletir', async () => {
    loginAs(['Audit.View']);
    const queries: string[] = [];
    server.use(
      http.get(`${API_URL}/api/audit-logs/operations`, () =>
        HttpResponse.json([{ code: 'LoginCommand', label: 'Giriş' }]),
      ),
      http.get(`${API_URL}/api/audit-logs`, ({ request }) => {
        queries.push(new URL(request.url).search);
        return HttpResponse.json({ items: [], page: 1, pageSize: 20, totalCount: 0 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/islem-kayitlari');
    await screen.findByText('İşlem türü', {}, T);
    await user.click(screen.getAllByRole('combobox')[0]!);
    await user.click(await screen.findByTitle('Giriş', {}, T));
    await waitFor(() =>
      expect(queries.some((q) => q.includes('operation=LoginCommand'))).toBe(true),
    );
  });
});

describe('İşlem kayıtları hane bağlantısı ve süzgeç dönüşümü', () => {
  it('Households.View* izni yoksa hane adı düz metin olur', async () => {
    loginAs(['Audit.View']);
    server.use(
      http.get(`${API_URL}/api/audit-logs/operations`, () => HttpResponse.json([])),
      http.get(`${API_URL}/api/audit-logs`, () =>
        HttpResponse.json({ items: [log('1')], page: 1, pageSize: 20, totalCount: 1 }),
      ),
    );
    renderApp('/islem-kayitlari');
    expect(await screen.findByText('1001 Yılmaz Hanesi', {}, T)).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: '1001 Yılmaz Hanesi' })).not.toBeInTheDocument();
  });

  it('tarih aralığı from/to (UTC ISO) ve işlemi yapan actorUserId olarak sunucuya gider', async () => {
    loginAs(['Audit.View', 'Users.Manage']);
    const queries: URLSearchParams[] = [];
    server.use(
      http.get(`${API_URL}/api/audit-logs/operations`, () => HttpResponse.json([])),
      http.get(`${API_URL}/api/users`, () =>
        HttpResponse.json({
          items: [
            {
              id: 'u-9',
              personId: 'p',
              fullName: 'Ayşe Muhasebe',
              maskedNationalId: '1**',
              phone: null,
              status: 'Active',
              householdMemberNo: null,
              roles: [],
            },
          ],
          page: 1,
          pageSize: 20,
          totalCount: 1,
        }),
      ),
      http.get(`${API_URL}/api/audit-logs`, ({ request }) => {
        queries.push(new URL(request.url).searchParams);
        return HttpResponse.json({ items: [], page: 1, pageSize: 20, totalCount: 0 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/islem-kayitlari');
    // İşlemi yapan seçici (işlem türünden sonraki ikinci combobox).
    await waitFor(() => expect(screen.getAllByRole('combobox').length).toBeGreaterThan(1));
    await user.click(screen.getAllByRole('combobox')[1]!);
    await user.click(await screen.findByTitle('Ayşe Muhasebe', {}, T));
    await waitFor(() => expect(queries.some((q) => q.get('actorUserId') === 'u-9')).toBe(true));

    await user.type(screen.getByPlaceholderText('Başlangıç'), '01.12.2026{enter}');
    await user.type(screen.getByPlaceholderText('Bitiş'), '03.12.2026{enter}');
    await waitFor(() => expect(queries.some((q) => q.has('from') && q.has('to'))).toBe(true));
    const q = queries.find((x) => x.has('from') && x.has('to'))!;
    const from = new Date(q.get('from')!);
    const to = new Date(q.get('to')!);
    expect(q.get('from')).toMatch(/Z$/);
    expect(q.get('to')).toMatch(/Z$/);
    // Yerel gün başı/sonu: 01.12 00:00 ile 03.12 23:59:59 arası 3 günlük pencere.
    expect(to.getTime() - from.getTime()).toBeGreaterThan(2.99 * 86400000);
    expect(to.getTime() - from.getTime()).toBeLessThan(3 * 86400000);
    expect(new Date(2026, 11, 1).getTime()).toBe(from.getTime());
  });
});
