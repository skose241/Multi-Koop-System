import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';

const T = { timeout: 10000 };
const none = { recorded: false, recordId: null, kg: null };

describe('Bugünkü listem', () => {
  it('sıralı haneleri gösterir; hızlı girişle kg kaydeder', async () => {
    loginAs(['Milk.Record.Create', 'Milk.Record.View']);
    const bodies: Record<string, unknown>[] = [];
    let recorded = false;
    server.use(
      http.get(`${API_URL}/api/milk/my-route`, () =>
        HttpResponse.json({
          date: '2026-12-09',
          routes: [
            {
              routeId: 'rt-1',
              name: 'Merkez Güzergah',
              households: [
                {
                  householdId: 'h-1',
                  memberNo: '1001',
                  displayName: 'Yılmaz Hanesi',
                  sortOrder: 1,
                  morning: recorded ? { recorded: true, recordId: 'r-1', kg: '22.000' } : none,
                  evening: none,
                },
                {
                  householdId: 'h-2',
                  memberNo: '1002',
                  displayName: 'Kaya Hanesi',
                  sortOrder: 2,
                  morning: { recorded: true, recordId: 'r-2', kg: '10.500' },
                  evening: none,
                },
              ],
            },
          ],
        }),
      ),
      http.post(`${API_URL}/api/milk/records`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        recorded = true;
        return HttpResponse.json({
          record: { id: 'r-1', kg: '22.000' },
          alreadyExisted: false,
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/listem');
    expect(await screen.findByText('Merkez Güzergah', {}, T)).toBeInTheDocument();
    // Sağım seçimi: sabah/akşam fark etmeksizin test sabit olsun diye Sabah'ı seç.
    await user.click(screen.getByText('Sabah', { selector: '.ant-segmented-item-label' }));
    const rows = screen.getAllByRole('row');
    const yilmaz = rows.find((r) => within(r).queryByText('Yılmaz Hanesi'))!;
    const kaya = rows.find((r) => within(r).queryByText('Kaya Hanesi'))!;
    expect(within(kaya).getByText('Kayıtlı')).toBeInTheDocument();
    await user.type(within(yilmaz).getByLabelText('Miktar (kg)'), '22');
    await user.click(within(yilmaz).getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toMatchObject({ householdId: 'h-1', kg: '22', session: 'Morning' });
    await waitFor(() => expect(within(yilmaz).getByText('Kayıtlı')).toBeInTheDocument(), T);
  });
});
