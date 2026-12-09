import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';

const T = { timeout: 10000 };
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const COLLECTOR = ['Milk.Record.Create', 'Milk.Record.View', 'Households.View.Basic'];
const ACCOUNTANT = ['Milk.Record.CorrectAny', 'Milk.Record.View', 'Households.View'];

const recordDto = (id = 'r-1', kg = '23.5') => ({
  id,
  clientId: 'c',
  householdId: 'h-1',
  memberNo: '1001',
  householdName: 'Yılmaz Hanesi',
  collectionDate: '2026-12-09',
  session: 'Morning',
  readKg: kg,
  correctedKg: null,
  kg,
  revision: 0,
  source: 'Manual',
  isOffRoute: false,
  collectorName: 'Toplayıcı',
  measuredAt: '2026-12-09T05:00:00Z',
  createdAt: '2026-12-09T05:00:00Z',
  lastCorrectedAt: null,
});

function mockHouseholds() {
  server.use(
    http.get(`${API_URL}/api/households`, () =>
      HttpResponse.json({
        items: [
          { id: 'h-1', memberNo: '1001', displayName: 'Yılmaz Hanesi', status: 'Active' },
          { id: 'h-2', memberNo: '1002', displayName: 'Kaya Hanesi', status: 'Active' },
        ],
        page: 1,
        pageSize: 20,
        totalCount: 2,
      }),
    ),
  );
}

async function pickHousehold(user: ReturnType<typeof userEvent.setup>, label: string) {
  await user.click(await screen.findByLabelText('Hane', {}, T));
  await user.keyboard('yil');
  await user.click(await screen.findByText(label, {}, T));
}

describe('Süt kaydı girme', () => {
  it('izni olmayan sayfaya erişemez', async () => {
    loginAs(['Milk.Record.View']);
    renderApp('/sut/kayit');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });

  it('UUID hata sonrası aynı kalır, başarıda yenilenir; kg noktalı string gider', async () => {
    loginAs(COLLECTOR);
    mockHouseholds();
    const bodies: Record<string, unknown>[] = [];
    let call = 0;
    server.use(
      http.post(`${API_URL}/api/milk/records`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        call++;
        if (call === 1) return problem(500, 'internal_error');
        return HttpResponse.json({ record: recordDto(), alreadyExisted: false });
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/kayit');
    await pickHousehold(user, '1001 · Yılmaz Hanesi');
    await user.type(screen.getByLabelText('Miktar (kg)'), '234,5');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(await screen.findByText(/Sunucu bir hata/, {}, T)).toBeInTheDocument();

    // Yeniden deneme: aynı UUID.
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(2), T);
    expect(bodies[0]!.clientId).toMatch(UUID);
    expect(bodies[1]!.clientId).toBe(bodies[0]!.clientId);
    expect(bodies[0]).toMatchObject({
      householdId: 'h-1',
      kg: '234.5',
      session: expect.stringMatching(/Morning|Evening/) as unknown,
      source: 'Manual',
      deviceReadingId: null,
    });
    expect(await screen.findByText(/Kayıt eklendi/, {}, T)).toBeInTheDocument();

    // Başarıdan sonra yeni kayıt: yeni UUID.
    await pickHousehold(user, '1001 · Yılmaz Hanesi');
    await user.type(screen.getByLabelText('Miktar (kg)'), '10');
    await user.click(await screen.findByRole('button', { name: /Kaydet/ }, T));
    await waitFor(() => expect(bodies).toHaveLength(3), T);
    expect(bodies[2]!.clientId).toMatch(UUID);
    expect(bodies[2]!.clientId).not.toBe(bodies[0]!.clientId);
  });

  it('çift tıklamada tek istek gönderir', async () => {
    loginAs(COLLECTOR);
    mockHouseholds();
    let count = 0;
    server.use(
      http.post(`${API_URL}/api/milk/records`, async () => {
        count++;
        await new Promise((r) => setTimeout(r, 300));
        return HttpResponse.json({ record: recordDto(), alreadyExisted: false });
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/kayit');
    await pickHousehold(user, '1001 · Yılmaz Hanesi');
    await user.type(screen.getByLabelText('Miktar (kg)'), '20');
    const button = screen.getByRole('button', { name: /Kaydet/ });
    await user.click(button);
    await user.click(button);
    await user.keyboard('{Enter}');
    expect(await screen.findByText(/Kayıt eklendi/, {}, T)).toBeInTheDocument();
    expect(count).toBe(1);
  });

  it('409 milk_record_exists: mevcut kaydı gösterir ve ayrıntıya bağlanır', async () => {
    loginAs(COLLECTOR);
    mockHouseholds();
    server.use(
      http.post(`${API_URL}/api/milk/records`, () =>
        problem(409, 'milk_record_exists', {
          existingRecord: {
            id: 'r-9',
            collectionDate: '2026-12-09',
            session: 'Morning',
            kg: 21.5,
            recordedAt: '2026-12-09T05:00:00Z',
            recordedByMe: false,
          },
        }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/sut/kayit');
    await pickHousehold(user, '1001 · Yılmaz Hanesi');
    await user.type(screen.getByLabelText('Miktar (kg)'), '20');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    expect(await screen.findByText(/zaten bir süt kaydı var/, {}, T)).toBeInTheDocument();
    expect(screen.getByText(/21,5 kg/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Kayıt ayrıntısını aç' })).toHaveAttribute(
      'href',
      '/sut/kayitlar/r-9',
    );
  });

  it('geçersiz kg istek göndermeden alan hatası verir', async () => {
    loginAs(COLLECTOR);
    mockHouseholds();
    let count = 0;
    server.use(
      http.post(`${API_URL}/api/milk/records`, () => {
        count++;
        return HttpResponse.json({ record: recordDto(), alreadyExisted: false });
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/kayit');
    await pickHousehold(user, '1001 · Yılmaz Hanesi');
    await user.type(screen.getByLabelText('Miktar (kg)'), '1,2345');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    expect(await screen.findByText(/3 ondalık/, {}, T)).toBeInTheDocument();
    expect(count).toBe(0);
  });

  it('cihaz 503: "elle girin" mesajı; başarıda kaynak Device gönderilir', async () => {
    loginAs(COLLECTOR);
    mockHouseholds();
    let available = false;
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.get(`${API_URL}/api/milk/device-reading`, () =>
        available
          ? HttpResponse.json({ kg: 24.5, measuredAt: '2026-12-09T05:01:00Z', readingId: 'dev-7' })
          : problem(503, 'device_unavailable'),
      ),
      http.post(`${API_URL}/api/milk/records`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json({ record: recordDto('r-2', '24.5'), alreadyExisted: false });
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/kayit');
    await pickHousehold(user, '1001 · Yılmaz Hanesi');
    await user.click(screen.getByRole('button', { name: /Cihazdan oku/ }));
    expect(await screen.findByText(/Değeri elle girin/, {}, T)).toBeInTheDocument();

    available = true;
    await user.click(screen.getByRole('button', { name: /Cihazdan oku/ }));
    await waitFor(() => expect(screen.getByLabelText('Miktar (kg)')).toHaveValue('24,5'), T);
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toMatchObject({
      kg: '24.5',
      source: 'Device',
      deviceReadingId: 'dev-7',
      measuredAt: '2026-12-09T05:01:00Z',
    });
  });

  it('cihaz değeri elle değiştirilirse kaynak Manual olur', async () => {
    loginAs(COLLECTOR);
    mockHouseholds();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.get(`${API_URL}/api/milk/device-reading`, () =>
        HttpResponse.json({ kg: 24.5, measuredAt: '2026-12-09T05:01:00Z', readingId: 'dev-7' }),
      ),
      http.post(`${API_URL}/api/milk/records`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json({ record: recordDto(), alreadyExisted: false });
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/kayit');
    await pickHousehold(user, '1001 · Yılmaz Hanesi');
    await user.click(screen.getByRole('button', { name: /Cihazdan oku/ }));
    await waitFor(() => expect(screen.getByLabelText('Miktar (kg)')).toHaveValue('24,5'), T);
    await user.clear(screen.getByLabelText('Miktar (kg)'));
    await user.type(screen.getByLabelText('Miktar (kg)'), '25');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toMatchObject({ kg: '25', source: 'Manual', deviceReadingId: null });
  });

  it('muhasebe (CorrectAny) için cihaz düğmesi görünmez', async () => {
    loginAs(ACCOUNTANT);
    renderApp('/sut/kayit');
    expect(await screen.findByLabelText('Miktar (kg)', {}, T)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Cihazdan oku/ })).not.toBeInTheDocument();
  });
});

describe('Tarih seçici sınırı', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-15T09:00:00+03:00'));
  });
  afterEach(() => vi.useRealTimers());

  async function openPicker() {
    const user = userEvent.setup();
    renderApp('/sut/kayit');
    await user.click(await screen.findByLabelText('Tarih', {}, T));
    return user;
  }
  const cell = (day: string) =>
    document.querySelector(`.ant-picker-dropdown td[title="${day}"]`) as HTMLElement | null;

  it('toplayıcı: bugün-2 seçilebilir, bugün-3 ve yarın seçilemez', async () => {
    loginAs(COLLECTOR);
    await openPicker();
    await waitFor(() => expect(cell('2026-12-13')).not.toBeNull(), T);
    expect(cell('2026-12-13')).not.toHaveClass('ant-picker-cell-disabled');
    expect(cell('2026-12-12')).toHaveClass('ant-picker-cell-disabled');
    expect(cell('2026-12-15')).not.toHaveClass('ant-picker-cell-disabled');
    expect(cell('2026-12-16')).toHaveClass('ant-picker-cell-disabled');
  });

  it('muhasebe: eski tarihler seçilebilir, gelecek seçilemez', async () => {
    loginAs(ACCOUNTANT);
    await openPicker();
    await waitFor(() => expect(cell('2026-12-01')).not.toBeNull(), T);
    expect(cell('2026-12-01')).not.toHaveClass('ant-picker-cell-disabled');
    expect(cell('2026-12-12')).not.toHaveClass('ant-picker-cell-disabled');
    expect(cell('2026-12-16')).toHaveClass('ant-picker-cell-disabled');
  });
});

describe('Süt kaydı girme: ek davranışlar', () => {
  it('tek Enter tek istek gönderir', async () => {
    loginAs(COLLECTOR);
    mockHouseholds();
    let count = 0;
    server.use(
      http.post(`${API_URL}/api/milk/records`, async () => {
        count++;
        await new Promise((r) => setTimeout(r, 200));
        return HttpResponse.json({ record: recordDto(), alreadyExisted: false });
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/kayit');
    await pickHousehold(user, '1001 · Yılmaz Hanesi');
    await user.type(screen.getByLabelText('Miktar (kg)'), '20{Enter}');
    expect(await screen.findByText(/Kayıt eklendi/, {}, T)).toBeInTheDocument();
    expect(count).toBe(1);
  });

  it('client_id_conflict: UUID yenilenir, mesaj ve mevcut kayıt bağlantısı gösterilir', async () => {
    loginAs(COLLECTOR);
    mockHouseholds();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/milk/records`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return problem(409, 'client_id_conflict', {
          existingRecord: {
            id: 'r-5',
            collectionDate: '2026-12-09',
            session: 'Morning',
            kg: 18,
            recordedAt: '2026-12-09T05:00:00Z',
            recordedByMe: true,
          },
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/kayit');
    await pickHousehold(user, '1001 · Yılmaz Hanesi');
    await user.type(screen.getByLabelText('Miktar (kg)'), '20');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    expect(
      await screen.findByText(
        /farklı bir değerle zaten gönderilmiş; mevcut kaydı kontrol edin/,
        {},
        T,
      ),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Kayıt ayrıntısını aç' })).toHaveAttribute(
      'href',
      '/sut/kayitlar/r-5',
    );
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(2), T);
    expect(bodies[1]!.clientId).not.toBe(bodies[0]!.clientId);
  });

  it('1000 kg ve üzerinde onay ister; vazgeçilirse istek gitmez', async () => {
    loginAs(COLLECTOR);
    mockHouseholds();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/milk/records`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json({ record: recordDto('r-1', '1000'), alreadyExisted: false });
      }),
    );
    const user = userEvent.setup();
    renderApp('/sut/kayit');
    await pickHousehold(user, '1001 · Yılmaz Hanesi');
    await user.type(screen.getByLabelText('Miktar (kg)'), '1.000');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    const dialog = await screen.findByRole('dialog', {}, T);
    expect(within(dialog).getAllByText('Emin misiniz?').length).toBeGreaterThan(0);
    await user.click(within(dialog).getByRole('button', { name: 'Vazgeç' }));
    expect(bodies).toHaveLength(0);
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    const dialog2 = (await screen.findAllByRole('dialog', {}, T)).at(-1)!;
    await user.click(within(dialog2).getByRole('button', { name: 'Evet, kaydet' }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toMatchObject({ kg: '1000' });
  });
});
