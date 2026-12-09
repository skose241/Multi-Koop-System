import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';

const T = { timeout: 10000 };

const item = (
  id: string,
  extra: Record<string, unknown> = {},
  routeName: string | null = 'Merkez',
) => ({
  record: {
    id,
    clientId: `c-${id}`,
    householdId: `h-${id}`,
    memberNo: `10${id}`,
    householdName: `Hane ${id}`,
    collectionDate: '2026-12-09',
    session: 'Morning',
    readKg: '20.000',
    correctedKg: null,
    kg: '20.000',
    revision: 0,
    source: 'Manual',
    isOffRoute: false,
    collectorName: 'Mehmet Toplayıcı',
    measuredAt: '2026-12-09T04:00:00Z',
    createdAt: '2026-12-09T04:00:00Z',
    lastCorrectedAt: null,
    ...extra,
  },
  routeName,
  routeOrder: routeName ? 1 : null,
});

describe('Günlük toplama listesi', () => {
  it('kayıtları, sunucudan gelen toplamları ve güzergah dışı etiketini gösterir; tutar sütunu yok', async () => {
    loginAs(['Milk.Record.View']);
    const urls: URL[] = [];
    server.use(
      http.get(`${API_URL}/api/milk/routes/options`, () =>
        HttpResponse.json([
          { id: 'rt-1', name: 'Merkez', isActive: true },
          { id: 'rt-0', name: 'Eski', isActive: false },
        ]),
      ),
      http.get(`${API_URL}/api/milk/records`, ({ request }) => {
        urls.push(new URL(request.url));
        return HttpResponse.json({
          date: '2026-12-09',
          records: {
            items: [
              item('1'),
              item(
                '2',
                { isOffRoute: true, revision: 1, correctedKg: '21.000', kg: '21.000' },
                null,
              ),
            ],
            page: 1,
            pageSize: 25,
            totalCount: 2,
          },
          totals: {
            recordCount: 2,
            householdCount: 2,
            totalKg: '41.000',
            morningKg: '41.000',
            eveningKg: '0',
            offRouteCount: 1,
            correctedCount: 1,
          },
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/gunluk');
    expect(await screen.findByText('Hane 1', {}, T)).toBeInTheDocument();
    expect(screen.getAllByText('41 kg')).toHaveLength(2); // toplam + sabah
    expect(screen.getByText('Güzergah dışı', { selector: '.ant-tag' })).toBeInTheDocument();
    expect(screen.getByText('Düzeltildi')).toBeInTheDocument();
    expect(screen.queryByRole('columnheader', { name: /Tutar|Fiyat/ })).not.toBeInTheDocument();
    expect(screen.getByText('Hane sayısı')).toBeInTheDocument();
    expect(screen.getByText('Kayıt sayısı')).toBeInTheDocument();
    // Güzergah süzgeci izinden bağımsız görünür; pasif güzergah işaretli ve sonda.
    await user.click(screen.getByLabelText('Güzergah'));
    expect(await screen.findByText('Eski (pasif)', {}, T)).toBeInTheDocument();
    await user.click(screen.getByText('Merkez', { selector: '.ant-select-item-option-content' }));
    await waitFor(() => expect(urls.at(-1)!.searchParams.get('routeId')).toBe('rt-1'), T);
    expect(screen.getAllByRole('link', { name: 'Ayrıntı' })[0]).toHaveAttribute(
      'href',
      '/sut/kayitlar/1',
    );

    await user.click(screen.getByRole('checkbox', { name: /Yalnızca güzergah dışı/ }));
    await waitFor(() => expect(urls.at(-1)!.searchParams.get('offRouteOnly')).toBe('true'), T);
  });
});
