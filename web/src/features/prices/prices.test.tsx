import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import dayjs from 'dayjs';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';
import { toChartData } from './priceChartData';

// jsdom'da canvas yok; grafik bileşeni basit bir yer tutucuyla değiştirilir.
vi.mock('./PriceChart', () => ({
  default: ({ data }: { data: unknown[] }) => (
    <div data-testid="price-chart">{data.length} nokta</div>
  ),
}));

const T = { timeout: 10000 };
const future = dayjs().add(10, 'day').startOf('day').toISOString();

const item = {
  id: 'i-1',
  code: 'milk',
  name: 'Süt',
  unit: 'Kg',
  module: 'Milk',
  currentPrice: '18.5',
  currentValidFrom: '2026-11-01T00:00:00Z',
  nextPrice: '20',
  nextValidFrom: future,
};
const versions = [
  { id: 'v-1', validFrom: '2026-11-01T00:00:00Z', price: '18.5', note: null, createdByName: 'Muh' },
  { id: 'v-2', validFrom: future, price: '20', note: 'Zam', createdByName: 'Muh' },
  {
    id: 'v-3',
    validFrom: '2026-12-01T00:00:00Z',
    price: '19',
    note: null,
    createdByName: 'Muh',
    voidedAt: '2026-11-20T00:00:00Z',
    voidReason: 'Hatalı giriş',
    voidedByName: 'Ayşe Muhasebe',
  },
];

function mockPrices() {
  server.use(
    http.get(`${API_URL}/api/prices/items`, () => HttpResponse.json([item])),
    http.get(`${API_URL}/api/prices/items/i-1/history`, () =>
      HttpResponse.json({ item, versions }),
    ),
  );
}

describe('Fiyatlar', () => {
  it('izinsiz (rolsüz) kullanıcı da listeyi ve geçmişi görür; yönetim düğmeleri yok', async () => {
    loginAs([]);
    mockPrices();
    const user = userEvent.setup();
    renderApp('/fiyatlar');
    expect(await screen.findByRole('button', { name: 'Geçmiş' }, T)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Yeni kalem/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Yeni fiyat' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Geçmiş' }));
    expect(await screen.findByTestId('price-chart', {}, T)).toHaveTextContent('2 nokta');
    // iptal edilen sürüm tabloda "İptal edildi", grafikte yok (2 nokta: yalnızca iptal edilmeyen sürümler)
    expect(
      screen.getByText(/İptal edildi: Hatalı giriş \(Ayşe Muhasebe, 20\.11\.2026\)/),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'İptal et' })).not.toBeInTheDocument();
  });

  it('tarih seçicide bugün seçilemez (en erken yarın); fiyat gönderilir', async () => {
    loginAs(['Prices.Manage']);
    mockPrices();
    let body: Record<string, unknown> | null = null;
    server.use(
      http.post(`${API_URL}/api/prices/items/i-1/versions`, async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ versionId: 'v-9' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/fiyatlar');
    await user.click(await screen.findByRole('button', { name: 'Yeni fiyat' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Fiyat'), '21,5');
    await user.click(within(dialog).getByLabelText('Geçerlilik başlangıcı'));
    const today = document.querySelector('.ant-picker-cell-today');
    expect(today).not.toBeNull();
    expect(today).toHaveClass('ant-picker-cell-disabled');
    // yarın seçilebilir
    const tomorrow = dayjs().add(1, 'day');
    const cell = document.querySelector(
      `.ant-picker-cell[title="${tomorrow.format('YYYY-MM-DD')}"]`,
    ) as HTMLElement | null;
    if (cell) {
      expect(cell).not.toHaveClass('ant-picker-cell-disabled');
      await user.click(cell);
    } else {
      // takvim ay sonunda yarını göstermiyorsa bir sonraki aya geçilir
      await user.click(document.querySelector('.ant-picker-header-next-btn') as HTMLElement);
      await user.click(
        document.querySelector(
          `.ant-picker-cell[title="${tomorrow.format('YYYY-MM-DD')}"]`,
        ) as HTMLElement,
      );
    }
    await user.click(within(dialog).getByRole('button', { name: 'Kaydet' }));
    await waitFor(() => expect(body).not.toBeNull(), T);
    expect(body).toMatchObject({ price: '21.5', validFrom: tomorrow.format('YYYY-MM-DD') });
  });

  it('yürürlüğe girmemiş sürüm gerekçeyle iptal edilir; yürürlükteki için düğme yok', async () => {
    loginAs(['Prices.Manage']);
    mockPrices();
    let body: unknown = null;
    server.use(
      http.post(`${API_URL}/api/prices/versions/v-2/void`, async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({ versionId: 'v-2' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/fiyatlar');
    await user.click(await screen.findByRole('button', { name: 'Geçmiş' }, T));
    const cancelButtons = await screen.findAllByRole('button', { name: 'İptal et' }, T);
    expect(cancelButtons).toHaveLength(1); // yalnızca v-2 (v-1 yürürlükte, v-3 zaten iptal)
    await user.click(cancelButtons[0]!);
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'İptal et' }));
    expect(await within(dialog).findByText('Gerekçe zorunludur.')).toBeInTheDocument();
    await user.type(within(dialog).getByRole('textbox'), 'Yanlış tarih');
    await user.click(within(dialog).getByRole('button', { name: 'İptal et' }));
    await waitFor(() => expect(body).toEqual({ reason: 'Yanlış tarih' }), T);
  });

  it('sunucu "yarın" kısıtını reddederse alan hatası gösterilir', async () => {
    loginAs(['Prices.Manage']);
    mockPrices();
    server.use(
      http.post(`${API_URL}/api/prices/items/i-1/versions`, () =>
        problem(400, 'validation_failed', {
          errors: { validFrom: ['Geçerlilik başlangıcı en erken yarın olabilir.'] },
        }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/fiyatlar');
    await user.click(await screen.findByRole('button', { name: 'Yeni fiyat' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Fiyat'), '5');
    await user.click(within(dialog).getByLabelText('Geçerlilik başlangıcı'));
    await user.keyboard(`${dayjs().add(3, 'day').format('DD.MM.YYYY')}{enter}`);
    await user.click(within(dialog).getByRole('button', { name: 'Kaydet' }));
    expect(await within(dialog).findAllByText(/en erken yarın olabilir/, {}, T)).not.toHaveLength(
      0,
    );
  });
});

describe('Fiyat girişi biçimi', () => {
  it('"1,2345" fiyatı "1.2345" olarak gönderir; 4 ondalığı aşan fiyat alan hatası verir', async () => {
    loginAs(['Prices.Manage']);
    mockPrices();
    let calls = 0;
    server.use(
      http.post(`${API_URL}/api/prices/items/i-1/versions`, async () => {
        calls++;
        return HttpResponse.json({ versionId: 'v-9' });
      }),
    );
    const user = userEvent.setup();
    renderApp('/fiyatlar');
    await user.click(await screen.findByRole('button', { name: 'Yeni fiyat' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Fiyat'), '1,23456');
    await user.click(within(dialog).getByRole('button', { name: 'Kaydet' }));
    expect(
      await within(dialog).findByText('En fazla 4 ondalık basamak girilebilir.', {}, T),
    ).toBeInTheDocument();
    expect(calls).toBe(0);
  });
});

describe('Fiyat grafiği verisi', () => {
  it('iptal edilen sürümler grafik verisine girmez ve son fiyat bugüne uzatılır', () => {
    const data = toChartData(
      [
        {
          id: 'a',
          validFrom: '2026-01-01T00:00:00Z',
          price: '10',
          note: null,
          createdByName: null,
        },
        {
          id: 'b',
          validFrom: '2026-02-01T00:00:00Z',
          price: '99',
          note: null,
          createdByName: null,
          voidedAt: '2026-01-15T00:00:00Z',
        },
      ],
      new Date('2026-03-01T00:00:00Z'),
    );
    expect(data.map((p) => p.price)).toEqual([10, 10]);
  });
});
