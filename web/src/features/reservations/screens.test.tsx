import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { getVisibleMenuItems } from '../../layout/menuConfig';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';
import { MACHINE, SUCU, T, YONETIM, mockBase, mockList, reservation, resource } from './testData';

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'], shouldAdvanceTime: true });
  vi.setSystemTime(new Date('2026-12-17T10:00:00Z'));
});
afterEach(() => {
  vi.useRealTimers();
});

describe('Menü: izne göre', () => {
  const has = (perms: string[]) => (wanted: readonly string[]) =>
    wanted.some((p) => perms.includes(p));
  const paths = (perms: string[]) =>
    getVisibleMenuItems(has(perms))
      .map((i) => i.path)
      .filter((p) => p.startsWith('/rezervasyonlar'));

  it('sucu, makine sorumlusu, yönetim kurulu ve izinsiz kullanıcı için farklı görünür', () => {
    expect(paths(['Water.Approve'])).toEqual([
      '/rezervasyonlar',
      '/rezervasyonlar/takvim',
      '/rezervasyonlar/kullanim',
      '/rezervasyonlar/havuzlar',
    ]);
    expect(paths(['Machine.Approve'])).toEqual([
      '/rezervasyonlar',
      '/rezervasyonlar/takvim',
      '/rezervasyonlar/kullanim',
    ]);
    expect(paths(['Reservations.Rules.Manage'])).toHaveLength(5);
    expect(paths([])).toEqual([]);
    // Yalnızca kendi hanesi için talep izni olan (çiftçi) web panelinde rezervasyon menüsü görmez.
    expect(paths(['Water.Request.Own', 'Machine.Request.Own'])).toEqual([]);
  });
});

describe('Kullanım saatleri', () => {
  const completed = (over: Record<string, unknown> = {}) =>
    reservation({
      status: 'Completed',
      actualStartAt: '2026-12-20T11:00:00Z',
      actualHours: '2.0',
      unitPrice: '30.00',
      chargeAmount: '60.00',
      completedByName: 'Sucu Ali',
      completedAt: '2026-12-20T14:00:00Z',
      ...over,
    });

  it('saati girilecek işler: bugüne kadar başlayan onaylılar sorgulanır; kaydedince sunucunun tutarı ve geç giriş notu gösterilir', async () => {
    loginAs(SUCU);
    mockBase();
    const urls: URL[] = [];
    mockList([reservation({ status: 'Approved', canComplete: true, canMarkNotUsed: true })], (u) =>
      urls.push(u),
    );
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/reservations/requests/rez-1/complete`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json(completed({ lateEntered: true }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/kullanim');
    await user.click(await screen.findByRole('button', { name: 'Kullanım saatini gir' }, T));
    expect(urls[0]!.searchParams.get('status')).toBe('Approved');
    expect(urls[0]!.searchParams.get('to')).toBe('2026-12-17');
    const dialog = await screen.findByRole('dialog');
    // Tutar hesabı istemcide yapılmaz: yalnızca açıklama ve sunucunun güncel saat ücreti görünür.
    expect(
      within(dialog).getByText(/Tutar kullanım gününün saat ücretiyle sunucuda hesaplanır/),
    ).toBeInTheDocument();
    expect(within(dialog).getByText('30,00 TL')).toBeInTheDocument();
    await user.click(await within(dialog).findByRole('button', { name: /Kullanımı kaydet/ }, T));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    // Öneri rezervasyon saatleridir (20.12.2026 14:00 Türkiye = 11:00 UTC, 2 saat).
    expect(bodies[0]).toEqual({ actualStartAt: '2026-12-20T11:00:00.000Z', actualHours: 2 });
    expect(
      await screen.findByText('Hesaba yazılan tutar (sunucu): 60,00 TL', {}, T),
    ).toBeInTheDocument();
    expect(screen.getByText(/şimdiki açık döneme yazıldı/)).toBeInTheDocument();
  });

  it('"kullanılmadı" gerekçesiz gönderilebilir', async () => {
    loginAs(SUCU);
    mockBase();
    mockList([reservation({ status: 'Approved', canComplete: true, canMarkNotUsed: true })]);
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/reservations/requests/rez-1/mark-unused`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json(reservation({ status: 'NotUsed' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/kullanim');
    await user.click(await screen.findByRole('button', { name: 'Kullanılmadı' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(await within(dialog).findByRole('button', { name: /Kullanılmadı/ }, T));
    await waitFor(() => expect(bodies).toEqual([{ reason: null }]), T);
  });

  it('düzeltme gerekçe ister ve sunucunun yeni tutarını gösterir; tamamlanmışı geri alma gerekçe ister', async () => {
    loginAs(SUCU);
    mockBase();
    mockList([completed({ canCorrect: true, canMarkNotUsed: true })]);
    const correctBodies: Record<string, unknown>[] = [];
    const undoBodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/reservations/requests/rez-1/correct`, async ({ request }) => {
        correctBodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json(completed({ actualHours: '1.5', chargeAmount: '45.00' }));
      }),
      http.post(`${API_URL}/api/reservations/requests/rez-1/mark-unused`, async ({ request }) => {
        undoBodies.push(await request.json());
        return HttpResponse.json(reservation({ status: 'NotUsed' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/kullanim');
    await user.click(await screen.findByRole('tab', { name: 'Girilmiş kullanımlar' }, T));
    // Düzeltme
    await user.click(await screen.findByRole('button', { name: 'Kullanımı düzelt' }, T));
    let dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText(/60,00 TL/)).toBeInTheDocument(); // şimdiki kayıt (sunucu tutarı)
    await user.click(await within(dialog).findByRole('button', { name: /Düzeltmeyi kaydet/ }, T));
    expect(
      await within(dialog).findByText('Düzeltme gerekçesi en az 3 karakter olmalı.'),
    ).toBeInTheDocument();
    expect(correctBodies).toHaveLength(0);
    await user.type(within(dialog).getByLabelText('Düzeltme gerekçesi'), 'Sayaç yanlış okundu');
    await user.click(await within(dialog).findByRole('button', { name: /Düzeltmeyi kaydet/ }, T));
    await waitFor(() => expect(correctBodies).toHaveLength(1), T);
    expect(correctBodies[0]).toMatchObject({
      actualStartAt: '2026-12-20T11:00:00.000Z',
      actualHours: 2,
      reason: 'Sayaç yanlış okundu',
    });
    expect(
      await screen.findByText('Hesaba yazılan tutar (sunucu): 45,00 TL', {}, T),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /Tamam|OK/ }));

    // Geri alma
    await user.click(await screen.findByRole('button', { name: 'Kullanımı geri al' }, T));
    dialog = (await screen.findByLabelText('Geri alma gerekçesi', {}, T)).closest(
      '[role=dialog]',
    ) as HTMLElement;
    await user.click(await within(dialog).findByRole('button', { name: /Geri al/ }, T));
    expect(await within(dialog).findByText('Gerekçe zorunludur.')).toBeInTheDocument();
    expect(undoBodies).toHaveLength(0);
    await user.type(within(dialog).getByLabelText('Geri alma gerekçesi'), 'Yanlış hane');
    await user.click(await within(dialog).findByRole('button', { name: /Geri al/ }, T));
    await waitFor(() => expect(undoBodies).toEqual([{ reason: 'Yanlış hane' }]), T);
  });

  it('fiyatı olmayan kaynakta sunucu price_not_defined derse su/makine ücreti olarak anlatılır', async () => {
    loginAs(SUCU);
    mockBase([resource({ currentHourlyPrice: null }), MACHINE]);
    mockList([reservation({ status: 'Approved', canComplete: true })]);
    server.use(
      http.post(`${API_URL}/api/reservations/requests/rez-1/complete`, () =>
        HttpResponse.json(
          { title: 'Hata', status: 409, code: 'price_not_defined' },
          { status: 409 },
        ),
      ),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/kullanim');
    await user.click(await screen.findByRole('button', { name: 'Kullanım saatini gir' }, T));
    const dialog = await screen.findByRole('dialog');
    expect(
      await within(dialog).findByText('Bu kaynak için saat ücreti girilmemiş', {}, T),
    ).toBeInTheDocument();
    await user.click(await within(dialog).findByRole('button', { name: /Kullanımı kaydet/ }, T));
    expect(await within(dialog).findByText(/saat ücreti tanımlı değil/, {}, T)).toBeInTheDocument();
  });

  it('ayrıntıda düzeltme geçmişi ve geç girilen kullanım açıklaması görünür; yönetim kurulunda işlem düğmesi yok', async () => {
    loginAs(YONETIM);
    server.use(
      http.get(`${API_URL}/api/reservations/requests/rez-1`, () =>
        HttpResponse.json({
          reservation: completed({
            lateEntered: true,
            correctionCount: 1,
            actualHours: '1.5',
            chargeAmount: '45.00',
          }),
          corrections: [
            {
              revision: 1,
              oldStatus: 'Completed',
              newStatus: 'Completed',
              oldActualStartAt: '2026-12-20T11:00:00Z',
              oldActualHours: '2.0',
              oldChargeAmount: '60.00',
              newActualStartAt: '2026-12-20T11:00:00Z',
              newActualHours: '1.5',
              newChargeAmount: '45.00',
              reason: 'Sayaç yanlış okundu',
              correctedByName: 'Sucu Ali',
              correctedAt: '2026-12-21T08:00:00Z',
            },
          ],
        }),
      ),
    );
    renderApp('/rezervasyonlar/rez-1');
    expect(await screen.findByText('Düzeltme geçmişi', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Sayaç yanlış okundu')).toBeInTheDocument();
    expect(screen.getByText(/şimdiki açık döneme yazıldı/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Kullanımı düzelt' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Kullanımı geri al' })).toBeNull();
  });
});

describe('Havuz durumu', () => {
  const pool = (over: Record<string, unknown> = {}) => ({
    id: 'pool-1',
    name: 'Aşağı Havuz',
    isActive: true,
    waterStatus: 'Sufficient',
    statusChangedAt: null,
    statusChangedByName: null,
    statusNote: null,
    wellCount: 2,
    ...over,
  });

  it('"Yok" seçilince etkilenen onaylı rezervasyonlar listelenir ve kendiliğinden iptal olmadıkları yazılır', async () => {
    loginAs(SUCU);
    mockBase([resource(), MACHINE], [pool()]);
    const bodies: unknown[] = [];
    server.use(
      http.get(`${API_URL}/api/reservations/pools/pool-1/affected-reservations`, () =>
        HttpResponse.json([reservation({ status: 'Approved' })]),
      ),
      http.post(`${API_URL}/api/reservations/pools/pool-1/status`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json(pool({ waterStatus: 'None' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/havuzlar');
    await user.click(await screen.findByRole('button', { name: 'Durumu değiştir' }, T));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).queryByText(/kendiliğinden iptal olmaz/)).toBeNull();
    await user.click(within(dialog).getByText('Yok'));
    expect(
      await within(dialog).findByText(
        /1 rezervasyon bu havuzdaki kuyularda henüz bitmedi\. Bunlar kendiliğinden iptal olmaz\./,
        {},
        T,
      ),
    ).toBeInTheDocument();
    expect(await within(dialog).findByText('1001 · Yılmaz Hanesi', {}, T)).toBeInTheDocument();
    await user.type(within(dialog).getByLabelText('Not'), 'Pompa arızası');
    await user.click(await within(dialog).findByRole('button', { name: /Kaydet/ }, T));
    await waitFor(() => expect(bodies).toEqual([{ status: 'None', note: 'Pompa arızası' }]), T);
  });

  it('yönetim kurulu havuz durumunu değiştiremez, yalnızca görür', async () => {
    loginAs(YONETIM);
    mockBase([], [pool({ waterStatus: 'Low' })]);
    renderApp('/rezervasyonlar/havuzlar');
    expect(await screen.findByText('Havuzda su: Az', {}, T)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Durumu değiştir' })).toBeNull();
  });
});

describe('Tanımlar ve ayarlar', () => {
  const settings = (over: Record<string, unknown> = {}) => ({
    waterMaxHours: '4',
    waterMinGapHours: 240,
    horizonDays: 30,
    farmerCancelHoursBefore: 24,
    machineMaxOpenRequests: 2,
    updatedAt: null,
    ...over,
  });
  const mockSettings = (s: Record<string, unknown>, onPut: (b: Record<string, unknown>) => void) =>
    server.use(
      http.get(`${API_URL}/api/reservations/settings`, () => HttpResponse.json(s)),
      http.put(`${API_URL}/api/reservations/settings`, async ({ request }) => {
        onPut((await request.json()) as Record<string, unknown>);
        return HttpResponse.json(s);
      }),
    );

  it('ara süresi gün olarak gösterilir ve saat olarak gönderilir (10 gün = 240 saat)', async () => {
    loginAs(YONETIM);
    mockBase();
    const puts: Record<string, unknown>[] = [];
    mockSettings(settings(), (b) => puts.push(b));
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/tanimlar');
    const value = await screen.findByLabelText('Ara süresi değeri', {}, T);
    expect(value).toHaveValue('10');
    expect(screen.getByTitle('gün')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Ayarları kaydet' }));
    await waitFor(() => expect(puts).toHaveLength(1), T);
    expect(puts[0]).toEqual({
      waterMaxHours: 4,
      waterMinGapHours: 240,
      horizonDays: 30,
      farmerCancelHoursBefore: 24,
      machineMaxOpenRequests: 2,
    });
    // 3 güne düşürülünce 72 saat gider.
    await user.clear(value);
    await user.type(value, '3');
    await user.click(await screen.findByRole('button', { name: /Ayarları kaydet/ }, T));
    await waitFor(() => expect(puts).toHaveLength(2), T);
    expect(puts[1]!.waterMinGapHours).toBe(72);
  });

  it('24 saatin katı olmayan ara süresi saat olarak gösterilir ve dokunulmadan kaydedilince bozulmaz', async () => {
    loginAs(YONETIM);
    mockBase();
    const puts: Record<string, unknown>[] = [];
    mockSettings(settings({ waterMinGapHours: 36 }), (b) => puts.push(b));
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/tanimlar');
    expect(await screen.findByLabelText('Ara süresi değeri', {}, T)).toHaveValue('36');
    expect(screen.getByTitle('saat')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Ayarları kaydet' }));
    await waitFor(() => expect(puts).toHaveLength(1), T);
    expect(puts[0]!.waterMinGapHours).toBe(36);
  });

  it('ücreti olmayan kaynak için uyarı; makine sınırları isteğe bağlı', async () => {
    loginAs(YONETIM);
    mockBase([resource(), { ...MACHINE, currentHourlyPrice: null }]);
    mockSettings(settings(), () => {});
    renderApp('/rezervasyonlar/tanimlar');
    expect(await screen.findByText('Saat ücreti girilmemiş: Traktör 1', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Ücret girilmedi')).toBeInTheDocument();
    expect(screen.getByText('üst sınır yok, ara süresi yok')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Fiyatlar ekranına git' })).toBeInTheDocument();
  });

  it('makine ekleme: sınırlar boş bırakılınca null gider', async () => {
    loginAs(YONETIM);
    mockBase([resource()]);
    mockSettings(settings(), () => {});
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/reservations/resources`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json(MACHINE, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/tanimlar');
    await user.click(await screen.findByRole('button', { name: /Kuyu \/ makine ekle/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByLabelText('Tür'));
    await user.click(
      await screen.findByText('Makine', { selector: '.ant-select-item-option-content' }, T),
    );
    await user.type(within(dialog).getByLabelText('Ad'), 'Traktör 2');
    await user.click(await within(dialog).findByRole('button', { name: /Kaydet/ }, T));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toMatchObject({
      kind: 'Machine',
      name: 'Traktör 2',
      poolId: null,
      maxHours: null,
      minGapHours: null,
    });
  });

  it('tanımlar ekranı yalnızca kural yönetimi iznine açıktır', async () => {
    loginAs(SUCU);
    mockBase();
    renderApp('/rezervasyonlar/tanimlar');
    await waitFor(() => expect(screen.queryByText('Rezervasyon ayarları')).toBeNull(), T);
    expect(screen.queryByRole('button', { name: 'Ayarları kaydet' })).toBeNull();
  });
});

describe('Fiyatlar ekranı: su ve makine kalemleri', () => {
  it('ücreti olmayan su/makine kaleminde uyarı çıkar', async () => {
    loginAs([]);
    server.use(
      http.get(`${API_URL}/api/prices/items`, () =>
        HttpResponse.json([
          {
            id: 'i-1',
            code: 'water',
            name: 'Su',
            unit: 'Hour',
            module: 'Water',
            currentPrice: null,
            currentValidFrom: null,
            nextPrice: null,
            nextValidFrom: null,
          },
          {
            id: 'i-2',
            code: 'machine-1',
            name: 'Traktör 1',
            unit: 'Hour',
            module: 'Machine',
            currentPrice: '250.00',
            currentValidFrom: '2026-12-01',
            nextPrice: null,
            nextValidFrom: null,
          },
        ]),
      ),
    );
    renderApp('/fiyatlar');
    expect(await screen.findByText('Ücret girilmedi', {}, T)).toBeInTheDocument();
    expect(screen.getAllByText('Ücret girilmedi')).toHaveLength(1);
    expect(screen.getByText('250,00 TL')).toBeInTheDocument();
  });
});

describe('Hakediş taslağı: kullanımı girilmemiş işler', () => {
  const period = {
    id: 'p-1',
    startDate: '2026-11-15',
    endDate: '2026-12-14',
    status: 'Open',
    closedAt: null,
  };
  const totals = {
    householdCount: 1,
    carryIn: '0.00',
    milkEarnings: '0.00',
    deductions: '0.00',
    payouts: '0.00',
    closingBalance: '0.00',
    totalPayable: '0.00',
    totalReceivable: '0.00',
  };
  const mockRun = (unenteredUsage: unknown) =>
    server.use(
      http.get(`${API_URL}/api/settlement/periods/p-1/settlement`, () =>
        HttpResponse.json({
          run: {
            id: 'r-1',
            period,
            status: 'Draft',
            revision: 1,
            preparedAt: '2026-12-15T10:00:00Z',
            preparedByName: 'Muhasebe',
            approvedAt: null,
            approvedByName: null,
            isStale: false,
            totals,
            unenteredUsage,
          },
          lines: { items: [], page: 1, pageSize: 50, totalCount: 0 },
        }),
      ),
    );

  it('uyarı listelenir; onayı engellemediği ve açık döneme yazılacağı söylenir', async () => {
    loginAs(['Ledger.View', 'Settlement.Approve', 'Water.Approve']);
    mockRun({
      count: 3,
      items: [
        {
          reservationId: 'rez-9',
          kind: 'Well',
          resourceName: 'Merkez Kuyu',
          householdId: 'h-1',
          memberNo: '1001',
          householdName: 'Yılmaz Hanesi',
          startAt: '2026-12-13T11:00:00Z',
          endAt: '2026-12-13T13:00:00Z',
        },
      ],
    });
    const user = userEvent.setup();
    renderApp('/donemler/p-1');
    expect(
      await screen.findByText('Kullanım saati girilmemiş 3 su/makine işi var', {}, T),
    ).toBeInTheDocument();
    expect(screen.getByText(/hakedişi onaylamayı engellemez/)).toBeInTheDocument();
    expect(
      screen.getByText(/açık döneme "geç girilen kullanım" olarak yazılır/),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Kullanım saatlerine git' })).toBeInTheDocument();
    await user.click(screen.getByText(/Liste \(1 \/ 3 iş gösteriliyor\)/));
    expect(await screen.findByText('13.12.2026 14:00 - 16:00', {}, T)).toBeInTheDocument();
  });

  it('uyarı yoksa hiçbir şey gösterilmez', async () => {
    loginAs(['Ledger.View']);
    mockRun({ count: 0, items: [] });
    renderApp('/donemler/p-1');
    expect(await screen.findByText(/Hakediş:/, {}, T)).toBeInTheDocument();
    expect(screen.queryByText(/Kullanım saati girilmemiş/)).toBeNull();
  });
});
