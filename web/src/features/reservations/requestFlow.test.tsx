import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';
import {
  MACHINE,
  MAKINE,
  SUCU,
  T,
  UUID,
  YONETIM,
  mockBase,
  mockHouseholds,
  mockList,
  reservation,
  resource,
} from './testData';

// Yalnızca Date sahtelenir (zamanlayıcılar gerçek): "bugün" 17.12.2026, Türkiye saati 13:00.
beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'], shouldAdvanceTime: true });
  vi.setSystemTime(new Date('2026-12-17T10:00:00Z'));
});
afterEach(() => {
  vi.useRealTimers();
});

const calendar = (items: unknown[]) =>
  server.use(http.get(`${API_URL}/api/reservations/calendar`, () => HttpResponse.json(items)));

async function pickHousehold(dialog: HTMLElement, user: ReturnType<typeof userEvent.setup>) {
  await user.click(within(dialog).getByLabelText('Hane'));
  await user.keyboard('yil');
  await user.click(await screen.findByText('1001 · Yılmaz Hanesi', {}, T));
}

const SLOT = 'Merkez Kuyu 2026-12-17 14:00 boş, talep aç';

describe('Çiftçi adına talep (takvimden boş saat kısayolu)', () => {
  it('saat Türkiye saati olarak gönderilir; sınır aşımında hangi sınır yazılır, gerekçeyle AYNI UUID ile yeniden gönderilir', async () => {
    loginAs(SUCU);
    mockBase();
    calendar([]);
    mockHouseholds();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/reservations/requests`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        if (bodies.length === 1) {
          return problem(409, 'reservation_max_duration', {
            detail: 'Süre 4 saat üst sınırını aşıyor.',
            canOverride: true,
            maxDuration: true,
            minGap: false,
            openLimit: false,
          });
        }
        return HttpResponse.json({ reservation: reservation(), alreadyExisted: false });
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/takvim');
    await user.click(await screen.findByRole('button', { name: SLOT }, T));
    const dialog = await screen.findByRole('dialog');
    await pickHousehold(dialog, user);
    await user.click(await within(dialog).findByRole('button', { name: /Talebi aç/ }, T));
    await waitFor(() => expect(bodies).toHaveLength(1), T);

    // Sınır türü yazılır, gerekçe istenir; gerekçesiz gönderilmez.
    expect(
      await within(dialog).findByText(/Aşılan sınır: tek seferlik üst süre sınırı/, {}, T),
    ).toBeInTheDocument();
    expect(within(dialog).getByText('Süre 4 saat üst sınırını aşıyor.')).toBeInTheDocument();
    await user.click(
      await within(dialog).findByRole('button', { name: /Gerekçeyle talebi aç/ }, T),
    );
    expect(await within(dialog).findByText('Gerekçe yazın.')).toBeInTheDocument();
    expect(bodies).toHaveLength(1);

    await user.type(
      within(dialog).getByLabelText('Sınırı aşma gerekçesi'),
      'Ekim sulaması gecikti',
    );
    await user.click(
      await within(dialog).findByRole('button', { name: /Gerekçeyle talebi aç/ }, T),
    );
    await waitFor(() => expect(bodies).toHaveLength(2), T);

    expect(bodies[0]!.clientId).toMatch(UUID);
    expect(bodies[1]!.clientId).toBe(bodies[0]!.clientId);
    expect(bodies[0]).toMatchObject({
      resourceId: 'r-well-1',
      householdId: 'h-1',
      // 17.12.2026 14:00-15:00 Türkiye saati = 11:00-12:00 UTC
      startAt: '2026-12-17T11:00:00.000Z',
      endAt: '2026-12-17T12:00:00.000Z',
      overrideReason: null,
    });
    expect(bodies[1]).toMatchObject({
      startAt: bodies[0]!.startAt,
      endAt: bodies[0]!.endAt,
      overrideReason: 'Ekim sulaması gecikti',
    });
  });

  it('çakışma gerekçeyle aşılamaz: gerekçe alanı çıkmaz; hata sonrası form ve UUID korunur', async () => {
    loginAs(SUCU);
    mockBase();
    calendar([]);
    mockHouseholds();
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/reservations/requests`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return problem(409, 'reservation_conflict');
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/takvim');
    await user.click(await screen.findByRole('button', { name: SLOT }, T));
    const dialog = await screen.findByRole('dialog');
    await pickHousehold(dialog, user);
    await user.type(within(dialog).getByLabelText('Not'), 'Pamuk tarlası');
    await user.click(await within(dialog).findByRole('button', { name: /Talebi aç/ }, T));
    expect(
      await within(dialog).findByText(/Çakışma hiçbir yolla aşılamaz/, {}, T),
    ).toBeInTheDocument();
    expect(within(dialog).queryByLabelText('Sınırı aşma gerekçesi')).toBeNull();
    // Form korunur: hane ve not yerinde, yeniden denemede aynı UUID.
    expect(within(dialog).getByLabelText('Not')).toHaveValue('Pamuk tarlası');
    await user.click(await within(dialog).findByRole('button', { name: /Talebi aç/ }, T));
    await waitFor(() => expect(bodies).toHaveLength(2), T);
    expect(bodies[1]!.clientId).toBe(bodies[0]!.clientId);
    expect(bodies[1]!.householdId).toBe('h-1');
  });

  it('sonucu belirsiz hatadan sonra aynı UUID; başarıdan sonra yeni talep yeni UUID alır', async () => {
    loginAs(SUCU);
    mockBase();
    calendar([]);
    mockHouseholds();
    const ids: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/reservations/requests`, async ({ request }) => {
        const b = (await request.json()) as Record<string, unknown>;
        ids.push(b.clientId);
        if (ids.length === 1) return problem(500, 'internal_error');
        return HttpResponse.json({ reservation: reservation(), alreadyExisted: false });
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/takvim');
    await user.click(await screen.findByRole('button', { name: SLOT }, T));
    let dialog = await screen.findByRole('dialog');
    await pickHousehold(dialog, user);
    await user.click(await within(dialog).findByRole('button', { name: /Talebi aç/ }, T));
    await waitFor(() => expect(ids).toHaveLength(1), T);
    await user.click(await within(dialog).findByRole('button', { name: /Talebi aç/ }, T));
    await waitFor(() => expect(ids).toHaveLength(2), T);
    expect(ids[1]).toBe(ids[0]);
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull(), T);

    // Yeni talep: yeni kimlik.
    await user.click(await screen.findByRole('button', { name: SLOT }, T));
    dialog = await screen.findByRole('dialog');
    await pickHousehold(dialog, user);
    await user.click(await within(dialog).findByRole('button', { name: /Talebi aç/ }, T));
    await waitFor(() => expect(ids).toHaveLength(3), T);
    expect(ids[2]).not.toBe(ids[0]);
  });

  it('çift tıklama tek istek gönderir', async () => {
    loginAs(SUCU);
    mockBase();
    calendar([]);
    mockHouseholds();
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/reservations/requests`, async ({ request }) => {
        bodies.push(await request.json());
        await new Promise((r) => setTimeout(r, 300));
        return HttpResponse.json({ reservation: reservation(), alreadyExisted: false });
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/takvim');
    await user.click(await screen.findByRole('button', { name: SLOT }, T));
    const dialog = await screen.findByRole('dialog');
    await pickHousehold(dialog, user);
    await user.dblClick(await within(dialog).findByRole('button', { name: /Talebi aç/ }, T));
    await new Promise((r) => setTimeout(r, 700));
    expect(bodies).toHaveLength(1);
  });

  it('havuzda su yoksa uyarı görünür; saat ücreti olmayan kaynakta uyarı çıkar', async () => {
    loginAs(SUCU);
    mockBase(
      [resource({ poolWaterStatus: 'None', currentHourlyPrice: null }), MACHINE],
      [
        {
          id: 'pool-1',
          name: 'Aşağı Havuz',
          isActive: true,
          waterStatus: 'None',
          wellCount: 1,
          statusChangedAt: null,
          statusChangedByName: null,
          statusNote: null,
        },
      ],
    );
    calendar([]);
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/takvim');
    expect(await screen.findByText('Havuzlarda su uyarısı', {}, T)).toBeInTheDocument();
    await user.click(await screen.findByRole('button', { name: SLOT }, T));
    const dialog = await screen.findByRole('dialog');
    expect(
      await within(dialog).findByText('Aşağı Havuz havuzunda su yok', {}, T),
    ).toBeInTheDocument();
    expect(within(dialog).getByText('Bu kaynak için saat ücreti girilmemiş')).toBeInTheDocument();
  });
});

describe('Takvim: gece yarısını aşan iş', () => {
  it('iş her iki günde de görünür, devam işaretiyle', async () => {
    loginAs(SUCU);
    mockBase();
    // 17.12.2026 23:00 - 18.12.2026 02:00 (Türkiye)
    calendar([
      reservation({
        status: 'Approved',
        startAt: '2026-12-17T20:00:00Z',
        endAt: '2026-12-17T23:00:00Z',
      }),
    ]);
    const user = userEvent.setup();
    renderApp('/rezervasyonlar/takvim');
    const link = await screen.findByRole('link', { name: /Dolu: Merkez Kuyu/ }, T);
    expect(link).toHaveAccessibleName(/17\.12\.2026 23:00 - 18\.12\.2026 02:00/);
    expect(link).toHaveTextContent('1001 Yılmaz Hanesi ▶');
    await user.click(screen.getByRole('button', { name: 'Sonraki' }));
    await waitFor(
      () =>
        expect(screen.getByRole('link', { name: /Dolu: Merkez Kuyu/ })).toHaveTextContent(
          '◀ 1001 Yılmaz Hanesi',
        ),
      T,
    );
    // 17'sinde başlayıp 18'inde biten iş 19'unda görünmez.
    await user.click(screen.getByRole('button', { name: 'Sonraki' }));
    await waitFor(
      () => expect(screen.queryByRole('link', { name: /Dolu: Merkez Kuyu/ })).toBeNull(),
      T,
    );
  });

  it('gün seçilmediyse bugünü izler: gece yarısından sonra tarih bayatlamaz', async () => {
    loginAs(SUCU);
    mockBase();
    calendar([]);
    renderApp('/rezervasyonlar/takvim');
    expect(await screen.findByText(/17\.12\.2026 Perşembe/, {}, T)).toBeInTheDocument();
    vi.setSystemTime(new Date('2026-12-17T21:05:00Z')); // 18.12.2026 00:05 Türkiye
    document.dispatchEvent(new Event('visibilitychange'));
    expect(await screen.findByText(/18\.12\.2026 Cuma/, {}, T)).toBeInTheDocument();
  });
});

describe('Liste ve onay', () => {
  it('yönetim kurulu salt okurdur: işlem düğmesi ve talep açma yok; süzgeçler ve aşım bilgisi görünür', async () => {
    loginAs(YONETIM);
    mockBase();
    mockList([
      reservation({
        exceededLimit: true,
        exceededMaxDuration: true,
        exceedReason: 'Ekim sulaması',
        exceededByName: 'Sucu Ali',
        selfApproved: true,
        status: 'Approved',
        // Can* bayrakları sunucudan: yönetim kurulunda hepsi false.
      }),
    ]);
    renderApp('/rezervasyonlar');
    expect(await screen.findByText('1001 · Yılmaz Hanesi', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Sınır aşıldı')).toBeInTheDocument();
    expect(screen.getByText('Kendi talebini onayladı')).toBeInTheDocument();
    expect(screen.getByText(/Gerekçe: Ekim sulaması/)).toBeInTheDocument();
    expect(screen.getByRole('switch', { name: 'Sınırı aşılanlar' })).toBeInTheDocument();
    expect(screen.getByRole('switch', { name: 'Kendi talebini onaylayanlar' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Ayrıntı' })).toBeInTheDocument();
    for (const name of [
      'Onayla',
      'Reddet',
      'İptal et',
      'Kullanım saatini gir',
      'Çiftçi adına talep aç',
    ]) {
      expect(screen.queryByRole('button', { name })).toBeNull();
    }
    expect(screen.getByText(/yalnızca görüntüleyebilirsiniz/)).toBeInTheDocument();
  });

  it('süzgeçler sorgu parametresine gider; varsayılan olarak yalnızca onay bekleyenler', async () => {
    loginAs(SUCU);
    mockBase();
    const urls: URL[] = [];
    mockList([reservation({ canApprove: true })], (u) => urls.push(u));
    const user = userEvent.setup();
    renderApp('/rezervasyonlar');
    await screen.findByText('1001 · Yılmaz Hanesi', {}, T);
    expect(urls[0]!.searchParams.get('pendingOnly')).toBe('true');
    await user.click(screen.getByRole('switch', { name: 'Sınırı aşılanlar' }));
    await waitFor(() => expect(urls.at(-1)!.searchParams.get('exceededOnly')).toBe('true'), T);
    await user.click(screen.getByRole('switch', { name: 'Kendi talebini onaylayanlar' }));
    await waitFor(() => expect(urls.at(-1)!.searchParams.get('selfApprovedOnly')).toBe('true'), T);
  });

  it('olduğu gibi onayda değişmeyen alanlar null gider', async () => {
    loginAs(SUCU);
    mockBase();
    mockList([reservation({ canApprove: true, canCancel: true })]);
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/reservations/requests/rez-1/approve`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json(reservation({ status: 'Approved' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar');
    await user.click(await screen.findByRole('button', { name: 'Onayla' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(await within(dialog).findByRole('button', { name: /Olduğu gibi onayla/ }, T));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toEqual({
      startAt: null,
      endAt: null,
      resourceId: null,
      operatorUserId: null,
      overrideReason: null,
      note: null,
    });
  });

  it('makinede operatör zorunlu: seçilmeden istek atılmaz, meşgul operatör seçilemez', async () => {
    loginAs(MAKINE);
    mockBase();
    mockList([
      reservation({
        kind: 'Machine',
        resourceId: 'r-mac-1',
        resourceName: 'Traktör 1',
        poolId: null,
        poolName: null,
        canApprove: true,
      }),
    ]);
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.get(`${API_URL}/api/reservations/machine-operators`, () =>
        HttpResponse.json([
          { userId: 'u-ahmet', fullName: 'Ahmet', isBusy: false },
          { userId: 'u-veli', fullName: 'Veli', isBusy: true },
        ]),
      ),
      http.post(`${API_URL}/api/reservations/requests/rez-1/approve`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        return HttpResponse.json(reservation({ status: 'Approved' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar');
    await user.click(await screen.findByRole('button', { name: 'Onayla' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(await within(dialog).findByRole('button', { name: /Olduğu gibi onayla/ }, T));
    expect(
      await within(dialog).findByText('Makine talebini onaylamak için operatör seçin.'),
    ).toBeInTheDocument();
    expect(bodies).toHaveLength(0);

    await user.click(within(dialog).getByLabelText('Operatör'));
    const busy = await screen.findByText('Veli (meşgul)', {}, T);
    expect(busy.closest('.ant-select-item')).toHaveClass('ant-select-item-option-disabled');
    await user.click(
      await screen.findByText('Ahmet', { selector: '.ant-select-item-option-content' }, T),
    );
    await user.click(await within(dialog).findByRole('button', { name: /Olduğu gibi onayla/ }, T));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect(bodies[0]).toMatchObject({ operatorUserId: 'u-ahmet', startAt: null, resourceId: null });
  });

  it('onayda yeni sınır ihlali: sınır yazılır, gerekçeyle aynı onay yeniden gönderilir', async () => {
    loginAs(SUCU);
    mockBase();
    mockList([reservation({ canApprove: true })]);
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/reservations/requests/rez-1/approve`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        if (bodies.length === 1) {
          return problem(409, 'reservation_min_gap', {
            detail: 'Aynı kuyuda en az 10 gün ara gerekir.',
            canOverride: true,
            minGap: true,
          });
        }
        return HttpResponse.json(reservation({ status: 'Approved' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar');
    await user.click(await screen.findByRole('button', { name: 'Onayla' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(await within(dialog).findByRole('button', { name: /Olduğu gibi onayla/ }, T));
    expect(
      await within(dialog).findByText(/iki rezervasyon arası en az süre/, {}, T),
    ).toBeInTheDocument();
    await user.type(within(dialog).getByLabelText('Sınırı aşma gerekçesi'), 'Su kıtlığı');
    await user.click(await within(dialog).findByRole('button', { name: /Gerekçeyle onayla/ }, T));
    await waitFor(() => expect(bodies).toHaveLength(2), T);
    expect(bodies[0]!.overrideReason).toBeNull();
    expect(bodies[1]!.overrideReason).toBe('Su kıtlığı');
  });

  it('kısa gerekçe gönderilmez; başka bir sınır aşılınca önceki gerekçe taşınmaz', async () => {
    loginAs(SUCU);
    mockBase();
    mockList([reservation({ canApprove: true })]);
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/reservations/requests/rez-1/approve`, () => {
        posts++;
        return posts === 1
          ? problem(409, 'reservation_max_duration', { canOverride: true, maxDuration: true })
          : problem(409, 'reservation_min_gap', { canOverride: true, minGap: true });
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar');
    await user.click(await screen.findByRole('button', { name: 'Onayla' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(await within(dialog).findByRole('button', { name: /Olduğu gibi onayla/ }, T));
    const box = await within(dialog).findByLabelText('Sınırı aşma gerekçesi', {}, T);
    await user.type(box, 'ok');
    await user.click(within(dialog).getByRole('button', { name: /Gerekçeyle onayla/ }));
    expect(within(dialog).getByText('Gerekçe en az 3 karakter olmalı.')).toBeInTheDocument();
    expect(posts).toBe(1);
    await user.type(box, ' tarla büyük');
    await user.click(within(dialog).getByRole('button', { name: /Gerekçeyle onayla/ }));
    expect(
      await within(dialog).findByText('Aşılan sınır: iki rezervasyon arası en az süre', {}, T),
    ).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Sınırı aşma gerekçesi')).toHaveValue('');
  });

  it('geri alınan kullanımda eski tutar yazmaz, borç olmadığı yazar', async () => {
    loginAs(SUCU);
    mockBase();
    server.use(
      http.get(`${API_URL}/api/reservations/requests/rez-1`, () =>
        HttpResponse.json({
          reservation: reservation({
            status: 'NotUsed',
            completedAt: '2026-12-16T10:00:00Z',
            actualStartAt: '2026-12-16T07:00:00Z',
            actualHours: '3',
            chargeAmount: '0',
            notUsedAt: '2026-12-17T09:00:00Z',
            notUsedByName: 'Sucu Ali',
          }),
          corrections: [],
        }),
      ),
    );
    renderApp('/rezervasyonlar/rez-1');
    expect(await screen.findByText(/Girilen kullanım geri alındı, borç yok/, {}, T)).toBeVisible();
    expect(screen.queryByText('Gerçek kullanım')).toBeNull();
  });

  it('red gerekçesi zorunludur ve gönderilir', async () => {
    loginAs(SUCU);
    mockBase();
    mockList([reservation({ canApprove: true })]);
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/reservations/requests/rez-1/reject`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json(reservation({ status: 'Rejected' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar');
    await user.click(await screen.findByRole('button', { name: 'Reddet' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(await within(dialog).findByRole('button', { name: /Reddet/ }, T));
    expect(await within(dialog).findByText('Gerekçe zorunludur.')).toBeInTheDocument();
    expect(bodies).toHaveLength(0);
    await user.type(within(dialog).getByLabelText('Red gerekçesi'), 'Havuz boş');
    await user.click(await within(dialog).findByRole('button', { name: /Reddet/ }, T));
    await waitFor(() => expect(bodies).toEqual([{ reason: 'Havuz boş' }]), T);
  });

  it('operatör değiştirme: meşgul operatör seçilemez, seçilen gönderilir', async () => {
    loginAs(MAKINE);
    mockBase();
    mockList([
      reservation({
        kind: 'Machine',
        resourceId: 'r-mac-1',
        resourceName: 'Traktör 1',
        status: 'Approved',
        operatorUserId: 'u-ahmet',
        operatorName: 'Ahmet',
        canChangeOperator: true,
      }),
    ]);
    const bodies: unknown[] = [];
    server.use(
      http.get(`${API_URL}/api/reservations/machine-operators`, () =>
        HttpResponse.json([
          { userId: 'u-mehmet', fullName: 'Mehmet', isBusy: false },
          { userId: 'u-veli', fullName: 'Veli', isBusy: true },
        ]),
      ),
      http.post(`${API_URL}/api/reservations/requests/rez-1/operator`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json(reservation({ status: 'Approved' }));
      }),
    );
    const user = userEvent.setup();
    renderApp('/rezervasyonlar');
    await user.click(await screen.findByRole('button', { name: 'Operatörü değiştir' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(await within(dialog).findByRole('button', { name: /Operatörü değiştir/ }, T));
    expect(await within(dialog).findByText('Operatör seçin.')).toBeInTheDocument();
    await user.click(within(dialog).getByLabelText('Yeni operatör'));
    await user.click(
      await screen.findByText('Mehmet', { selector: '.ant-select-item-option-content' }, T),
    );
    await user.click(await within(dialog).findByRole('button', { name: /Operatörü değiştir/ }, T));
    await waitFor(() => expect(bodies).toEqual([{ operatorUserId: 'u-mehmet' }]), T);
  });

  it('durum, işaretler, saat değişikliği ve havuz uyarısı satırda görünür', async () => {
    loginAs(SUCU);
    mockBase([resource({ poolWaterStatus: 'Low' }), MACHINE]);
    mockList([
      reservation({
        timeChanged: true,
        requestedStartAt: '2026-12-20T09:00:00Z',
        requestedEndAt: '2026-12-20T10:00:00Z',
        lateEntered: true,
        status: 'Completed',
      }),
    ]);
    renderApp('/rezervasyonlar');
    expect(await screen.findByText('Saat değiştirildi', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Çiftçi adına')).toBeInTheDocument();
    expect(screen.getByText('Geç girilen kullanım')).toBeInTheDocument();
    expect(screen.getByText('İstenen: 20.12.2026 12:00 - 13:00')).toBeInTheDocument();
    expect(screen.getByText('20.12.2026 14:00 - 16:00')).toBeInTheDocument();
    expect(await screen.findByText('Havuzda su: Az', {}, T)).toBeInTheDocument();
  });
});
