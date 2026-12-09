import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';
import {
  T,
  UUID,
  VET_PERMS,
  detail,
  mockAnimals,
  mockHouseholds,
  mockPriceItems,
} from './testData';

type User = ReturnType<typeof userEvent.setup>;

async function pickHousehold(user: User) {
  await user.click(await screen.findByLabelText('Hane', {}, T));
  await user.keyboard('yil');
  await user.click(await screen.findByText('1001 · Yılmaz Hanesi', {}, T));
}

async function pickItem(user: User, name: RegExp) {
  await user.click(await screen.findByLabelText('Kalem (satır 1)', {}, T));
  await user.click(await screen.findByText(name, {}, T));
}

async function fill(user: User) {
  await pickHousehold(user);
  await pickItem(user, /^Muayene/);
  const qty = screen.getByLabelText('Miktar (satır 1)');
  await user.clear(qty);
  await user.type(qty, '2');
  await user.type(screen.getByLabelText('İşlem açıklaması'), 'Aşı yapıldı');
}

const created = () => ({ record: detail(), alreadyExisted: false });

function setup() {
  loginAs(VET_PERMS);
  mockHouseholds();
  mockPriceItems();
  mockAnimals();
}

describe('Yeni veteriner işlemi: form kuralları', () => {
  it('boş formda alan hataları gösterilir ve istek atılmaz', async () => {
    setup();
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/vet/records`, () => {
        posts++;
        return HttpResponse.json(created());
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/yeni');
    await user.click(await screen.findByRole('button', { name: /Kaydet/ }, T));
    expect(await screen.findByText('Müşteri seçin.', {}, T)).toBeInTheDocument();
    expect(screen.getByText('İşlem açıklaması zorunludur.')).toBeInTheDocument();
    expect(screen.getByText('Fiyat listesinden kalem seçin.')).toBeInTheDocument();
    expect(posts).toBe(0);
  });

  it('iç not alanı "çiftçi görmez" uyarısı taşır, açıklama "çiftçi görür" der', async () => {
    setup();
    renderApp('/veteriner/islemler/yeni');
    expect(
      await screen.findByText('Çiftçi görmez. Yalnızca siz görürsünüz.', {}, T),
    ).toBeInTheDocument();
    expect(screen.getByText('Çiftçi bu açıklamayı görür.')).toBeInTheDocument();
  });

  it('miktar en çok 3 ondalık; geçersiz miktar ve fiyat satırda hata verir', async () => {
    setup();
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/yeni');
    await pickHousehold(user);
    await pickItem(user, /^Muayene/);
    const qty = screen.getByLabelText('Miktar (satır 1)');
    await user.clear(qty);
    await user.type(qty, '1,2345');
    await user.clear(screen.getByLabelText('Birim fiyat (satır 1)'));
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    expect(
      await screen.findByText('En fazla 3 ondalık basamak girilebilir.', {}, T),
    ).toBeInTheDocument();
    expect(screen.getByText('Birim fiyat girin.')).toBeInTheDocument();
  });

  it('fiyat listesinden seçince birim fiyat varsayılan gelir; tutar tahmini gösterilir', async () => {
    setup();
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/yeni');
    await pickItem(user, /^Antibiyotik/);
    expect(screen.getByLabelText('Birim fiyat (satır 1)')).toHaveValue('80,5');
    const qty = screen.getByLabelText('Miktar (satır 1)');
    await user.clear(qty);
    await user.type(qty, '3');
    expect(screen.getAllByText('241,50 TL').length).toBeGreaterThan(0);
    expect(screen.getByText(/kayıtlı tutarları sunucu hesaplar/)).toBeInTheDocument();
  });

  it('gönderilen gövde: Türkiye saati UTC ISO, noktalı miktar/fiyat, iç not boşsa null', async () => {
    setup();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/vet/records`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json(created());
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/yeni');
    await fill(user);
    const price = screen.getByLabelText('Birim fiyat (satır 1)');
    await user.clear(price);
    await user.type(price, '1.234,5');
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    const b = bodies[0]!;
    expect(b.requestId).toMatch(UUID);
    expect(b.householdId).toBe('h-1');
    expect(b.customerId).toBeNull();
    expect(b.performedAt).toMatch(/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:00\.000Z$/);
    expect(b.internalNote).toBeNull();
    expect(b.nextCheckDate).toBeNull();
    expect(b.nextCheckKind).toBeNull();
    expect(b.description).toBe('Aşı yapıldı');
    expect(b.lines).toEqual([
      {
        lineId: null,
        priceItemId: 'pi-1',
        kind: null,
        name: null,
        unit: null,
        quantity: '2',
        unitPrice: '1234.5',
      },
    ]);
    // Başarı: tutar sunucudan gelir; ayrıntı bağlantısı
    expect(await screen.findByText('İşlem kaydedildi.', {}, T)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'İşlem ayrıntısı' })).toHaveAttribute(
      'href',
      '/veteriner/islemler/r-1',
    );
  });
});

describe('Yeni veteriner işlemi: işlem zamanı', () => {
  afterEach(() => vi.useRealTimers());

  it('dokunulmamış zaman ilk gönderimde sabitlenir, yeniden denemede aynı kalır; başarıdan sonra yeniden sabitlenir', async () => {
    setup();
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-09T09:00:30Z'));
    const times: string[] = [];
    let call = 0;
    server.use(
      http.post(`${API_URL}/api/vet/records`, async ({ request }) => {
        times.push(((await request.json()) as { performedAt: string }).performedAt);
        call++;
        if (call === 1) return problem(500, 'internal_error');
        return HttpResponse.json(created());
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/yeni');
    await fill(user);
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(times).toHaveLength(1), T);
    vi.setSystemTime(new Date('2026-12-09T09:40:30Z')); // form 40 dk açık kaldı
    await user.click(await screen.findByRole('button', { name: /Kaydet/ }, T));
    await waitFor(() => expect(times).toHaveLength(2), T);
    expect(times[0]).toBe('2026-12-09T09:00:00.000Z');
    expect(times[1]).toBe(times[0]);
    await screen.findByText('İşlem kaydedildi.', {}, T);
    await fill(user);
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(times).toHaveLength(3), T);
    expect(times[2]).toBe('2026-12-09T09:40:00.000Z');
  });
});

describe('Yeni veteriner işlemi: requestId yaşam döngüsü', () => {
  it('hata sonrası aynı requestId, başarıda yenilenir, çakışmada yenilenir', async () => {
    setup();
    const ids: string[] = [];
    let call = 0;
    server.use(
      http.post(`${API_URL}/api/vet/records`, async ({ request }) => {
        const body = (await request.json()) as { requestId: string };
        ids.push(body.requestId);
        call++;
        if (call === 1) return problem(500, 'internal_error');
        if (call === 3) return problem(409, 'client_id_conflict');
        return HttpResponse.json(created());
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/yeni');
    await fill(user);
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(ids).toHaveLength(1), T);
    // 1. hata: aynı kimlikle yeniden dene -> başarı
    await user.click(await screen.findByRole('button', { name: /Kaydet/ }, T));
    await waitFor(() => expect(ids).toHaveLength(2), T);
    expect(ids[1]).toBe(ids[0]);
    await screen.findByText('İşlem kaydedildi.', {}, T);
    // başarı sonrası yeni form: yeni kimlik; bu kez sunucu çakışma döner
    await fill(user);
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    await waitFor(() => expect(ids).toHaveLength(3), T);
    expect(ids[2]).not.toBe(ids[1]);
    expect(
      await screen.findByText(/gönderim kimliği başka bir kayıtla kullanılmış/, {}, T),
    ).toBeInTheDocument();
    // çakışmadan sonra kimlik yenilenir
    await user.click(await screen.findByRole('button', { name: /Kaydet/ }, T));
    await waitFor(() => expect(ids).toHaveLength(4), T);
    expect(ids[3]).not.toBe(ids[2]);
  });

  it('çift tıklama tek istek gönderir (çift submit kilidi)', async () => {
    setup();
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/vet/records`, async () => {
        posts++;
        await new Promise((r) => setTimeout(r, 300));
        return HttpResponse.json(created());
      }),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/yeni');
    await fill(user);
    await user.dblClick(screen.getByRole('button', { name: /Kaydet/ }));
    await screen.findByText('İşlem kaydedildi.', {}, T);
    expect(posts).toBe(1);
  });

  it('alreadyExisted: bilgilendirici mesaj gösterilir', async () => {
    setup();
    server.use(
      http.post(`${API_URL}/api/vet/records`, () =>
        HttpResponse.json({ record: detail(), alreadyExisted: true }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/veteriner/islemler/yeni');
    await fill(user);
    await user.click(screen.getByRole('button', { name: /Kaydet/ }));
    expect(await screen.findByText(/daha önce zaten kaydedilmişti/, {}, T)).toBeInTheDocument();
  });
});
