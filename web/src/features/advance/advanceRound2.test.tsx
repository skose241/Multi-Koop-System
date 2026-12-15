import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';
import {
  APPROVED,
  APPROVER,
  CASHIER,
  T,
  advance,
  mockAdvanceList,
  mockHouseholds,
} from '../cash/testData';

const detail = (req: unknown) => ({ request: req, context: null });
const mockDetail = (req: unknown) =>
  server.use(http.get(`${API_URL}/api/advance/requests/a-1`, () => HttpResponse.json(detail(req))));

describe('Avans iptal gerekçesi rol bazlı', () => {
  it('talebi açan (onay yetkisi yok) gerekçesiz iptal eder: alan isteğe bağlı, reason null gider', async () => {
    loginAs(CASHIER);
    mockDetail(advance({ canCancel: true }));
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/cancel`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json(advance({ status: 'Cancelled' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/avans/a-1');
    await user.click(await screen.findByRole('button', { name: 'Talebi iptal et' }, T));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/isteğe bağlı/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: /^İptal et/ }));
    await waitFor(() => expect(bodies).toEqual([{ reason: null }]), T);
  });

  it('onaylayan olarak onaylı avansı iptalde gerekçe zorunlu', async () => {
    loginAs(APPROVER);
    mockDetail(advance({ ...APPROVED, canCancel: true }));
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/cancel`, () => {
        posts++;
        return HttpResponse.json(advance({ status: 'Cancelled' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/avans/a-1');
    await user.click(await screen.findByRole('button', { name: 'Onaylı avansı iptal et' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: /^İptal et/ }));
    expect(await within(dialog).findByText('Gerekçe zorunludur.')).toBeInTheDocument();
    expect(posts).toBe(0);
  });

  it('onay yetkisi olan ama beklemedeki talebi iptalde gerekçe isteğe bağlı', async () => {
    loginAs(APPROVER);
    mockDetail(advance({ canCancel: true }));
    renderApp('/avans/a-1');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Talebi iptal et' }, T));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/isteğe bağlı/)).toBeInTheDocument();
  });
});

describe('Avans talebi: kimlik ve mevcut talep bağlantısı', () => {
  async function submit(user: ReturnType<typeof userEvent.setup>) {
    await user.click(await screen.findByRole('button', { name: /Yeni talep/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByLabelText('Hane'));
    await user.keyboard('yil');
    await user.click(await screen.findByText('1001 · Yılmaz Hanesi', {}, T));
    await user.type(within(dialog).getByLabelText('Tutar'), '100');
    await user.click(within(dialog).getByRole('button', { name: /Talebi aç/ }));
    return dialog;
  }

  it('client_id_conflict sonrası kimlik yenilenir', async () => {
    loginAs(CASHIER);
    mockAdvanceList([]);
    mockHouseholds();
    const ids: string[] = [];
    server.use(
      http.post(`${API_URL}/api/advance/requests`, async ({ request }) => {
        ids.push(((await request.json()) as { clientId: string }).clientId);
        return problem(409, 'client_id_conflict');
      }),
    );
    const user = userEvent.setup();
    renderApp('/avans');
    const dialog = await submit(user);
    await waitFor(() => expect(ids).toHaveLength(1), T);
    await user.click(await within(dialog).findByRole('button', { name: /Talebi aç/ }, T));
    await waitFor(() => expect(ids).toHaveLength(2), T);
    expect(ids[1]).not.toBe(ids[0]);
  });

  it('advance_open_exists: "Mevcut talebi aç" bağlantısı', async () => {
    loginAs(CASHIER);
    mockAdvanceList([]);
    mockHouseholds();
    server.use(
      http.post(`${API_URL}/api/advance/requests`, () =>
        problem(409, 'advance_open_exists', { existingAdvanceId: 'a-7' }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/avans');
    const dialog = await submit(user);
    const link = await within(dialog).findByRole('link', { name: 'Mevcut talebi aç' }, T);
    expect(link).toHaveAttribute('href', '/avans/a-7');
  });
});
