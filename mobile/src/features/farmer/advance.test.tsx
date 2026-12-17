import { act, screen, waitFor } from '@testing-library/react-native';
import { json, problem, type RecordedRequest } from '../../test/fetchMock';
import { freezeDate, renderFarmerApp } from '../../test/farmerApp';
import { advance, balanceOverview, paged } from '../../test/fixtures';
import { press, typeInto } from '../../test/renderApp';

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => jest.useRealTimers());

const PERMS = ['Advance.Request.Own', 'Ledger.View.Own'];
const LIST = 'GET /api/advance/requests';
const REQUEST = 'POST /api/advance/requests';

type Routes = Parameters<typeof renderFarmerApp>[0];

const base: Routes = {
  'GET /api/ledger/households/h1/balance': () => json(200, balanceOverview('-450.00')),
};

/** Açık talep sorgusu (`openOnly`) ile tam liste aynı uçtur; sunucu davranışını taklit eder. */
const advanceList =
  (all: () => unknown[]) =>
  (req: RecordedRequest): Response => {
    const items =
      req.query.get('openOnly') === 'true'
        ? (all() as { status: string }[]).filter(
            (a) => a.status === 'Requested' || a.status === 'Approved',
          )
        : all();
    return json(200, paged(items.slice(0, Number(req.query.get('pageSize') ?? 20))));
  };

/** Açık talebi YÜKLENMİŞ kart (tutar yazılı). Yüklenmeden basılırsa kart istek ekranına gider; testler ona takılmasın. */
const OPEN_CARD = /^Avans\. .*₺/;

async function openRequestForm(extra: Routes = {}, permissions = PERMS) {
  const api = await renderFarmerApp({ ...base, ...extra }, { permissions });
  await press(/^Avans\. /);
  await screen.findByText(/Avans, ödendiğinde hesabınıza borç yazılır\./);
  return api;
}

async function fillAndReview(amount: string, note?: string) {
  await typeInto('Tutar (₺)', amount);
  if (note) await typeInto('Not (isteğe bağlı)', note);
  await press('Devam');
}

describe('Ana sayfada avans kartı', () => {
  it('açık talep yoksa "Avans iste" der; yalnızca kendi hanesinin açık talebi sorulur', async () => {
    const api = await renderFarmerApp(
      { ...base, [LIST]: () => json(200, paged([])) },
      { permissions: PERMS },
    );
    expect(await screen.findByText('Açık talebiniz yok. Avans iste.')).toBeTruthy();
    const q = api.of(LIST)[0]!.query;
    expect(q.get('householdId')).toBe('h1');
    expect(q.get('openOnly')).toBe('true');
  });

  it('açık talep varsa durumunu ve tutarını gösterir; dokununca taleplerime gider', async () => {
    await renderFarmerApp(
      { ...base, [LIST]: () => json(200, paged([advance()])) },
      { permissions: PERMS },
    );
    expect(await screen.findByText('Onay bekliyor')).toBeTruthy();
    expect(screen.getByText('1.250,00 ₺')).toBeTruthy();
    await press(/^Avans\. Onay bekliyor/);
    expect(await screen.findByText('Avans taleplerim')).toBeTruthy();
  });

  it('izin yoksa kart yok ve avans ucu hiç çağrılmaz', async () => {
    const api = await renderFarmerApp(base, { permissions: ['Ledger.View.Own'] });
    expect(screen.queryByLabelText(/^Avans\. /)).toBeNull();
    expect(api.count(LIST)).toBe(0);
  });

  it('süresi dolmuş onaylı talep "Süresi doldu" yazar', async () => {
    await renderFarmerApp(
      {
        ...base,
        [LIST]: () =>
          json(
            200,
            paged([
              advance({
                status: 'Approved',
                isExpiredNow: true,
                expiresAt: '2026-12-10T00:00:00+03:00',
              }),
            ]),
          ),
      },
      { permissions: PERMS },
    );
    expect(await screen.findByText('Süresi doldu')).toBeTruthy();
  });
});

describe('Avans talebi', () => {
  it('tutar -> özet -> onayla: kendi hanesi ve Türkçe tutarla gönderilir; bakiye ve borç notu görünür', async () => {
    let created = false;
    const api = await openRequestForm({
      [LIST]: (req) => advanceList(() => (created ? [advance({ amount: '1250.50' })] : []))(req),
      [REQUEST]: () => {
        created = true;
        return json(200, { request: advance({ amount: '1250.50' }), alreadyExisted: false });
      },
    });
    expect(await screen.findByText('450,00 ₺')).toBeTruthy(); // güncel bakiye (borçlu)
    expect(screen.getByText('Borcunuz var')).toBeTruthy();
    await fillAndReview('1.250,5', 'Yem parası');
    expect(await screen.findByText('Talep özeti')).toBeTruthy();
    expect(screen.getByText('1.250,50 ₺')).toBeTruthy();
    expect(screen.getByText('Yem parası')).toBeTruthy();
    expect(api.count(REQUEST)).toBe(0); // özette henüz gönderilmedi
    await press('Talebi gönder');
    expect(await screen.findByText('Onay bekliyor')).toBeTruthy();
    const sent = api.of(REQUEST)[0]!.body as Record<string, unknown>;
    expect(sent).toMatchObject({ householdId: 'h1', amount: '1250.50', note: 'Yem parası' });
    expect(sent.clientId).toMatch(/^[0-9a-f-]{36}$/);
  });

  it('boş ya da karışık biçimli tutar gönderilmez, sessizce çevrilmez', async () => {
    const api = await openRequestForm({ [LIST]: () => json(200, paged([])) });
    await press('Devam');
    expect(await screen.findByText('Tutarı yazın.')).toBeTruthy();
    await typeInto('Tutar (₺)', '1.250.50');
    await press('Devam');
    expect(await screen.findByText(/Kuruş için virgül kullanın/)).toBeTruthy();
    expect(screen.queryByText('Talep özeti')).toBeNull();
    expect(api.count(REQUEST)).toBe(0);
  });

  it('ağ hatasında "kaydedilmedi" denmez; aynı veriyle tekrar AYNI kimlikle gider, veri değişince yeni kimlik', async () => {
    let calls = 0;
    const api = await openRequestForm({
      [LIST]: () => json(200, paged([])),
      [REQUEST]: () => {
        calls += 1;
        return calls <= 2
          ? (new Error('ağ yok') as unknown as Response)
          : json(200, { request: advance({ amount: '900.00' }), alreadyExisted: false });
      },
    });
    await fillAndReview('500');
    await press('Talebi gönder');
    const uncertain = await screen.findByText(/Talebiniz gönderilmiş olabilir/);
    expect(uncertain.props.children).not.toMatch(/kaydedilmedi/);
    expect(uncertain.props.children).toMatch(/güvenlidir/);
    await press('Talebi gönder');
    await waitFor(() => expect(api.count(REQUEST)).toBe(2));
    const [first, second] = api.of(REQUEST).map((r) => r.body as { clientId: string });
    expect(second!.clientId).toBe(first!.clientId);

    // Veri değişti: yeni kimlik.
    await press('Düzelt');
    await typeInto('Tutar (₺)', '900');
    await press('Devam');
    await press('Talebi gönder');
    await waitFor(() => expect(api.count(REQUEST)).toBe(3));
    expect((api.of(REQUEST)[2]!.body as { clientId: string }).clientId).not.toBe(first!.clientId);
  });

  it('yanıtı kaybolan önceki talep sonuçlanmışsa yeni talep açılmış gibi gösterilmez; tekrar yeni kimlikle gider', async () => {
    let calls = 0;
    const api = await openRequestForm({
      [LIST]: () => json(200, paged([])),
      [REQUEST]: () => {
        calls += 1;
        if (calls === 1) return new Error('ağ yok') as unknown as Response;
        return calls === 2
          ? json(200, { request: advance({ status: 'Paid' }), alreadyExisted: true })
          : json(200, { request: advance(), alreadyExisted: false });
      },
    });
    await fillAndReview('1250');
    await press('Talebi gönder');
    await screen.findByText(/Talebiniz gönderilmiş olabilir/);
    await press('Talebi gönder');
    expect(await screen.findByText(/Yeni talep AÇILMADI.*Ödendi/)).toBeTruthy();
    await press('Talebi gönder');
    await waitFor(() => expect(api.count(REQUEST)).toBe(3));
    const ids = api.of(REQUEST).map((r) => (r.body as { clientId: string }).clientId);
    expect(ids[1]).toBe(ids[0]);
    expect(ids[2]).not.toBe(ids[0]);
    expect(await screen.findByText('Avans taleplerim')).toBeTruthy();
  });

  it('çift dokunuş tek istek üretir', async () => {
    let release: (r: Response) => void = () => undefined;
    const api = await openRequestForm({
      [LIST]: () => json(200, paged([])),
      [REQUEST]: () => new Promise<Response>((resolve) => (release = resolve)),
    });
    await fillAndReview('500');
    const button = await screen.findByLabelText('Talebi gönder');
    // Aynı anda iki dokunuş (tek `act` içinde, gerçek çift dokunuş gibi arka arkaya).
    const event = { stopPropagation: () => undefined, nativeEvent: {} };
    const tap = () => (button.props.onClick as (e: unknown) => void)(event);
    await act(async () => {
      tap();
      tap();
    });
    await waitFor(() => expect(api.count(REQUEST)).toBe(1));
    release(json(200, { request: advance(), alreadyExisted: false }));
    expect(await screen.findByText('Avans taleplerim')).toBeTruthy();
    expect(api.count(REQUEST)).toBe(1);
  });

  it('sunucu 409 (zaten açık talep) anlaşılır yazılır ve açık talep gösterilir', async () => {
    let open = false;
    await openRequestForm({
      [LIST]: (req) => advanceList(() => (open ? [advance()] : []))(req),
      [REQUEST]: () => {
        open = true;
        return json(409, {
          status: 409,
          code: 'advance_open_exists',
          detail: 'x',
          existingAdvanceId: 'ad1',
        });
      },
    });
    await fillAndReview('500');
    await press('Talebi gönder');
    expect(await screen.findByText('Açık talebiniz var')).toBeTruthy();
    expect(screen.getByText(/Zaten açık bir avans talebiniz var/)).toBeTruthy();
  });

  it('açık talep varken form yerine o talep gösterilir', async () => {
    const api = await renderFarmerApp(
      { ...base, [LIST]: () => json(200, paged([advance({ amount: '700.00' })])) },
      { permissions: PERMS },
    );
    // Ana sayfa kartı açık talep olduğu için Taleplerim'e gider; formu doğrudan açmak için "Avans iste" yolu yok.
    await press(OPEN_CARD);
    expect(
      await screen.findByText(
        'Açık bir talebiniz var. Yeni talep için önce o sonuçlanmalı ya da iptal edilmeli.',
      ),
    ).toBeTruthy();
    expect(screen.queryByLabelText('Avans iste')).toBeNull();
    expect(api.count(REQUEST)).toBe(0);
  });
});

describe('Taleplerim', () => {
  const hist = [
    advance({
      id: 'a3',
      status: 'Approved',
      expiresAt: '2026-12-17T00:00:00+03:00',
      canCancel: true,
    }),
    advance({
      id: 'a2',
      status: 'Rejected',
      decisionNote: 'Bakiye yetersiz',
      amount: '300.00',
      canCancel: false,
    }),
    advance({
      id: 'a1',
      status: 'Paid',
      paidAt: '2026-11-20T10:00:00+03:00',
      amount: '100.00',
      canCancel: false,
    }),
  ];

  it('durum, tutar, tarih, red gerekçesi ve SON ödeme günü (expiresAt günü değil, bir önceki gün)', async () => {
    await renderFarmerApp(
      { ...base, [LIST]: () => json(200, paged(hist)) },
      { permissions: PERMS },
    );
    await press(OPEN_CARD);
    expect(await screen.findByText('Avans taleplerim')).toBeTruthy();
    expect(await screen.findByText(/Son ödeme günü: 16\.12\.2026/)).toBeTruthy();
    expect(screen.queryByText(/17\.12\.2026/)).toBeNull();
    expect(screen.getByText('Red gerekçesi: Bakiye yetersiz')).toBeTruthy();
    expect(screen.getByText('Reddedildi')).toBeTruthy();
    expect(screen.getByText('Ödendi')).toBeTruthy();
    expect(screen.getByText('300,00 ₺')).toBeTruthy();
  });

  it('personel izinli olsa da liste her zaman kendi hanesi için istenir (başkalarının talebi karışmaz)', async () => {
    const api = await renderFarmerApp(
      {
        ...base,
        [LIST]: () =>
          json(200, paged([advance({ id: 'mine', status: 'Rejected', canCancel: false })])),
      },
      {
        permissions: [
          ...PERMS,
          'Advance.Request',
          'Advance.Approve',
          'Advance.Payout',
          'Ledger.View',
        ],
      },
    );
    await press(OPEN_CARD);
    await screen.findByText('Avans taleplerim');
    const calls = api.of(LIST);
    expect(calls.length).toBeGreaterThan(1);
    for (const c of calls) expect(c.query.get('householdId')).toBe('h1');
  });

  it('talep açarken de kendi hanesi gönderilir (personel izinleri olsa bile)', async () => {
    const api = await openRequestForm(
      {
        [LIST]: () => json(200, paged([])),
        [REQUEST]: () => json(200, { request: advance(), alreadyExisted: false }),
        'GET /api/advance/settings': () =>
          json(200, { expiryDays: 7, isDefault: true, updatedAt: null }),
      },
      [...PERMS, 'Advance.Request', 'Advance.Approve'],
    );
    await fillAndReview('100');
    await press('Talebi gönder');
    await waitFor(() => expect(api.count(REQUEST)).toBe(1));
    expect((api.of(REQUEST)[0]!.body as { householdId: string }).householdId).toBe('h1');
  });

  it('iptal: onay penceresi, gerekçe istenmez; sonra liste yenilenir', async () => {
    let cancelled = false;
    const api = await renderFarmerApp(
      {
        ...base,
        [LIST]: () =>
          json(200, paged([advance(cancelled ? { status: 'Cancelled', canCancel: false } : {})])),
        'POST /api/advance/requests/ad1/cancel': () => {
          cancelled = true;
          return json(200, advance({ status: 'Cancelled', canCancel: false }));
        },
      },
      { permissions: PERMS },
    );
    await press(OPEN_CARD);
    await press('Talebi iptal et');
    expect(await screen.findByText('Talep iptal edilsin mi?')).toBeTruthy();
    expect(api.count('POST /api/advance/requests/ad1/cancel')).toBe(0);
    await press('Evet, iptal et');
    expect(await screen.findByText('İptal edildi')).toBeTruthy();
    expect(api.of('POST /api/advance/requests/ad1/cancel')[0]!.body).toEqual({ reason: null });
    expect(screen.queryByLabelText('Talebi iptal et')).toBeNull();
  });

  it('iptal 409 olursa (başka yerden değişmiş) anlaşılır yazılır ve liste yenilenir', async () => {
    const api = await renderFarmerApp(
      {
        ...base,
        [LIST]: () => json(200, paged([advance()])),
        'POST /api/advance/requests/ad1/cancel': () => problem(409, 'advance_invalid_state', 'x'),
      },
      { permissions: PERMS },
    );
    await press(OPEN_CARD);
    await screen.findByText('Avans taleplerim');
    const before = api.count(LIST);
    await press('Talebi iptal et');
    await press('Evet, iptal et');
    expect(await screen.findByText(/durumu değişmiş/)).toBeTruthy();
    await waitFor(() => expect(api.count(LIST)).toBeGreaterThan(before));
  });

  it('hanesi olmayan hesap için talep ekranı hane yok der, hiçbir şey sormaz', async () => {
    const api = await renderFarmerApp(base, { permissions: PERMS, householdId: null });
    expect(screen.queryByLabelText(/^Avans\. /)).toBeNull();
    expect(api.count(LIST)).toBe(0);
  });
});
