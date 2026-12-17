import { act, screen, waitFor } from '@testing-library/react-native';
import { emitNetInfo } from '../../test/collectApp';
import { json, problem } from '../../test/fetchMock';
import { freezeDate, renderFarmerApp } from '../../test/farmerApp';
import {
  advance,
  cashCurrent,
  cashDay,
  creditSale,
  creditSaleList,
  paged,
} from '../../test/fixtures';
import { press, typeInto } from '../../test/renderApp';

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => jest.useRealTimers());

type Routes = Parameters<typeof renderFarmerApp>[0];

const SALE_PERMS = ['Credit.Sale.Create', 'Households.ViewBasic'];
const CREATE = 'POST /api/shop/credit-sales';
const SALES = 'GET /api/shop/credit-sales';
const HOUSEHOLDS = 'GET /api/households';

const households = () =>
  json(
    200,
    paged([
      {
        id: 'h2',
        memberNo: '2002',
        displayName: 'Komşu Hane',
        status: 'Active',
        notificationChannel: null,
        responsible: null,
      },
    ]),
  );

/** Kasiyer hesabı: hanesi olmayabilir (personel). */
const render = (routes: Routes, permissions: string[], householdId: string | null = null) =>
  renderFarmerApp(routes, { permissions, householdId });

async function pickHousehold() {
  await typeInto('Hane ara', 'Komşu');
  await press('Seç: Komşu Hane, üye no 2002');
}

async function openSaleForm(routes: Routes = {}, permissions = SALE_PERMS) {
  const api = await render({ [HOUSEHOLDS]: households, ...routes }, permissions);
  await press(/^Veresiye satış\./);
  await screen.findByLabelText('Fiş toplamı (₺)');
  return api;
}

async function review(amount = '320,50', receipt = 'F-1') {
  await pickHousehold();
  await typeInto('Fiş toplamı (₺)', amount);
  if (receipt) await typeInto('Fiş no (örnek: 1712-01)', receipt);
  await press('Devam');
  await screen.findByText('Satış özeti');
}

describe('Ana sayfada kasiyer kartları', () => {
  it('hanesi olmayan personelde de görünür; izin yoksa görünmez', async () => {
    await render({}, [...SALE_PERMS, 'Advance.Payout']);
    expect(await screen.findByLabelText(/^Veresiye satış\./)).toBeTruthy();
    expect(screen.getByLabelText(/^Avans ödemesi\./)).toBeTruthy();
    expect(screen.getByText(/Hesabınıza bağlı bir hane yok/)).toBeTruthy();
  });

  it('yalnızca eski tarihli veresiye izni (CreateAnyDate) de veresiye kartını açar', async () => {
    await render({}, ['Credit.Sale.CreateAnyDate']);
    expect(await screen.findByLabelText(/^Veresiye satış\./)).toBeTruthy();
    expect(screen.queryByLabelText(/^Avans ödemesi\./)).toBeNull();
  });

  it('izin yoksa kartlar yok', async () => {
    await render({}, ['Ledger.View.Own']);
    expect(screen.queryByLabelText(/^Veresiye satış\./)).toBeNull();
    expect(screen.queryByLabelText(/^Avans ödemesi\./)).toBeNull();
  });
});

describe('Veresiye girişi', () => {
  it('hane ara -> tutar, fiş no -> özet -> kaydet: doğru gövde, bugünün tarihi, Türkçe tutar', async () => {
    const api = await openSaleForm({
      [CREATE]: (req) =>
        json(200, {
          sale: creditSale({ amount: '320.50' }),
          alreadyExisted: false,
          echo: req.body,
        }),
    });
    await review();
    expect(screen.getByText('Komşu Hane (üye no 2002)')).toBeTruthy();
    expect(screen.getByText('320,50 ₺')).toBeTruthy();
    expect(screen.getByText('10.12.2026')).toBeTruthy();
    expect(api.count(CREATE)).toBe(0);
    await press('Kaydet');
    expect(await screen.findByText('Satış kaydedildi')).toBeTruthy();
    const body = api.of(CREATE)[0]!.body as Record<string, unknown>;
    expect(body).toMatchObject({
      householdId: 'h2',
      amount: '320.50',
      receiptNo: 'F-1',
      description: null,
      saleDate: '2026-12-10',
    });
    expect(body.clientId).toMatch(/^[0-9a-f-]{36}$/);
    const search = api.of(HOUSEHOLDS)[0]!.query;
    expect(search.get('search')).toBe('Komşu');
    expect(search.get('status')).toBe('Active');
  });

  it('tarih: bugün, dün, 2 gün önce; daha eskisi yok. Seçilen tarih gönderilir', async () => {
    const api = await openSaleForm({
      [CREATE]: () => json(200, { sale: creditSale(), alreadyExisted: false }),
    });
    expect(screen.getByLabelText('Bugün, 10.12.2026, seçili')).toBeTruthy();
    expect(screen.getByLabelText('Dün, 09.12.2026')).toBeTruthy();
    expect(screen.getByLabelText('2 gün önce, 08.12.2026')).toBeTruthy();
    expect(screen.queryByLabelText(/07\.12\.2026/)).toBeNull();
    await press('2 gün önce, 08.12.2026');
    await review();
    expect(screen.getByText('08.12.2026')).toBeTruthy();
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(1));
    expect((api.of(CREATE)[0]!.body as { saleDate: string }).saleDate).toBe('2026-12-08');
  });

  it('boş ya da belirsiz tutar, boş fiş no ve seçilmemiş hane engellenir', async () => {
    const api = await openSaleForm();
    await press('Devam');
    expect(await screen.findByText('Önce haneyi seçin.')).toBeTruthy();
    expect(await screen.findByText('Tutarı yazın.')).toBeTruthy();
    expect(await screen.findByText('Fiş no girin.')).toBeTruthy();
    await typeInto('Fiş toplamı (₺)', '1.250.50');
    await press('Devam');
    expect(await screen.findByText(/Kuruş için virgül kullanın/)).toBeTruthy();
    expect(api.count(CREATE)).toBe(0);
  });

  it('ağ hatasında sonuç belirsiz denir; aynı veriyle AYNI kimlik, veri değişince yeni kimlik, başarıdan sonra yeni kimlik', async () => {
    let calls = 0;
    const api = await openSaleForm({
      [CREATE]: () => {
        calls += 1;
        return calls === 1
          ? (new Error('ağ yok') as unknown as Response)
          : json(200, { sale: creditSale(), alreadyExisted: calls === 2 });
      },
    });
    await review();
    await press('Kaydet');
    const text = await screen.findByText(/Satış kaydedilmiş olabilir/);
    expect(text.props.children).not.toMatch(/kaydedilmedi/);
    await press('Kaydet'); // aynı veri
    expect(await screen.findByText(/zaten kayıtlıydı; yeni kayıt YAZILMADI/)).toBeTruthy();
    expect(screen.getByText('Bu ayrı bir satışsa yeniden girin.')).toBeTruthy();
    expect(screen.getByText(/Kayıtlı satışın tarihi: 10\.12\.2026/)).toBeTruthy();
    const [a, b] = api.of(CREATE).map((r) => (r.body as { clientId: string }).clientId);
    expect(b).toBe(a);

    // Başarıdan sonra aynı bilgilerle yeni satış: yeni kimlik.
    await review();
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(3));
    expect((api.of(CREATE)[2]!.body as { clientId: string }).clientId).not.toBe(a);
  });

  it('fiş tutarı değişince yeni kimlik gider', async () => {
    let calls = 0;
    const api = await openSaleForm({
      [CREATE]: () =>
        ++calls === 1
          ? (new Error('ağ yok') as unknown as Response)
          : json(200, { sale: creditSale(), alreadyExisted: false }),
    });
    await review('100');
    await press('Kaydet');
    await screen.findByText(/Satış kaydedilmiş olabilir/);
    await press('Düzelt');
    await typeInto('Fiş toplamı (₺)', '110');
    await press('Devam');
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(2));
    const [a, b] = api.of(CREATE).map((r) => (r.body as { clientId: string }).clientId);
    expect(b).not.toBe(a);
  });

  it('aynı fiş no (409) anlaşılır yazılır', async () => {
    await openSaleForm({
      [CREATE]: () => json(409, { status: 409, code: 'receipt_no_exists', existingSaleId: 's9' }),
      [SALES]: () => json(200, creditSaleList([])),
    });
    await review();
    await press('Kaydet');
    expect(await screen.findByText(/fiş numarası bu hanede zaten girilmiş/)).toBeTruthy();
  });

  it('çift dokunuş tek istek üretir', async () => {
    let release: (r: Response) => void = () => undefined;
    const api = await openSaleForm({
      [CREATE]: () => new Promise<Response>((r) => (release = r)),
    });
    await review();
    const button = await screen.findByLabelText('Kaydet');
    const event = { stopPropagation: () => undefined, nativeEvent: {} };
    const tap = () => (button.props.onClick as (e: unknown) => void)(event);
    await act(async () => {
      tap();
      tap();
    });
    await waitFor(() => expect(api.count(CREATE)).toBe(1));
    await act(async () => release(json(200, { sale: creditSale(), alreadyExisted: false })));
    expect(await screen.findByText('Satış kaydedildi')).toBeTruthy();
    expect(api.count(CREATE)).toBe(1);
  });

  it('internet yoksa söyler, kaydet kapalıdır ve hiçbir istek/kuyruk oluşmaz', async () => {
    const api = await openSaleForm({
      [CREATE]: () => json(200, { sale: creditSale(), alreadyExisted: false }),
    });
    await review();
    await emitNetInfo(false);
    expect(await screen.findByText(/İnternet yok/)).toBeTruthy();
    expect((await screen.findByLabelText('Kaydet')).props.accessibilityState?.disabled).toBe(true);
    await press('Kaydet');
    expect(api.count(CREATE)).toBe(0);
    // Bağlantı gelince açılır.
    await emitNetInfo(true);
    await waitFor(() => expect(screen.queryByText(/İnternet yok/)).toBeNull());
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(1));
  });

  it('uygulama internetsiz açılmışsa da ekran bunu söyler', async () => {
    await render({ [HOUSEHOLDS]: households }, SALE_PERMS);
    await emitNetInfo(false);
    await press(/^Veresiye satış\./);
    expect(await screen.findByText(/İnternet yok/)).toBeTruthy();
  });
});

describe('Bugünkü satışlarım', () => {
  const mine = creditSale();
  const others = creditSale({
    id: 's2',
    createdByUserId: 'u9',
    householdName: 'Başka Kasiyer Satışı',
  });
  const yesterday = creditSale({
    id: 's3',
    createdAt: '2026-12-09T08:00:00+00:00',
    householdName: 'Dünkü Satış',
  });
  const cancelled = creditSale({
    id: 's4',
    isCancelled: true,
    canCancel: false,
    amount: '10.00',
    householdName: 'İptal Hane',
  });

  async function openToday(routes: Routes = {}, permissions = SALE_PERMS) {
    const api = await render(
      {
        [HOUSEHOLDS]: households,
        [SALES]: () => json(200, creditSaleList([mine, others, yesterday, cancelled])),
        ...routes,
      },
      permissions,
    );
    await press(/^Veresiye satış\./);
    await press('Bugünkü satışlarım');
    await screen
      .findByText('Bugünkü satışlarım', { selector: undefined } as never)
      .catch(() => undefined);
    return api;
  }

  it('yalnızca kendi bugün girdiği satışlar görünür; toplam kuruşla hesaplanır, iptaller toplama girmez', async () => {
    const api = await openToday();
    expect(await screen.findByText('Komşu Hane')).toBeTruthy();
    expect(screen.queryByText('Başka Kasiyer Satışı')).toBeNull();
    expect(screen.queryByText('Dünkü Satış')).toBeNull();
    expect(screen.getByText('İptal Hane')).toBeTruthy();
    expect(screen.getByText('İptal edildi')).toBeTruthy();
    expect(await screen.findByText('1 satış, toplam 320,50 ₺')).toBeTruthy();
    const q = api.of(SALES)[0]!.query;
    expect(q.get('from')).toBe('2026-12-08');
    expect(q.get('to')).toBe('2026-12-10');
  });

  it('iptal: gerekçe zorunlu (en az 3 karakter); gerekçeyle iptal edilir', async () => {
    let cancelledNow = false;
    const api = await openToday({
      [SALES]: () =>
        json(
          200,
          creditSaleList([
            cancelledNow ? creditSale({ isCancelled: true, canCancel: false }) : mine,
          ]),
        ),
      'POST /api/shop/credit-sales/s1/cancel': () => {
        cancelledNow = true;
        return json(200, creditSale({ isCancelled: true }));
      },
    });
    await press('İptal et: Komşu Hane, 320,50 ₺');
    expect(await screen.findByText('Satış iptal edilsin mi?')).toBeTruthy();
    expect(screen.getByText(/Komşu Hane \(üye no 2002\), 320,50 ₺/)).toBeTruthy();
    await typeInto('Gerekçe', 'ab');
    await press('Satışı iptal et');
    expect(await screen.findByText('Gerekçe en az 3 karakter olmalı.')).toBeTruthy();
    expect(api.count('POST /api/shop/credit-sales/s1/cancel')).toBe(0);
    await typeInto('Gerekçe', 'Yanlış fiş girildi');
    await press('Satışı iptal et');
    expect(await screen.findByText('Satış iptal edildi')).toBeTruthy();
    expect(api.of('POST /api/shop/credit-sales/s1/cancel')[0]!.body).toEqual({
      reason: 'Yanlış fiş girildi',
    });
    await press('Tamam');
    expect(await screen.findByText('İptal edildi')).toBeTruthy();
  });

  it('canCancel yoksa iptal düğmesi yok; iptal 409 olursa anlatılır ve liste yenilenir', async () => {
    const api = await openToday({
      [SALES]: () =>
        json(
          200,
          creditSaleList([
            mine,
            creditSale({ id: 's5', canCancel: false, householdName: 'Eski Satış' }),
          ]),
        ),
      'POST /api/shop/credit-sales/s1/cancel': () =>
        problem(409, 'conflict', 'Bu satış zaten iptal edilmiş.'),
    });
    await screen.findByText('Eski Satış');
    expect(screen.getAllByLabelText(/^İptal et:/)).toHaveLength(1);
    const before = api.count(SALES);
    await press('İptal et: Komşu Hane, 320,50 ₺');
    await typeInto('Gerekçe', 'Yanlış fiş');
    await press('Satışı iptal et');
    expect(await screen.findByText('Satış iptal edilemedi')).toBeTruthy();
    expect(screen.getByText('Bu satış zaten iptal edilmiş.')).toBeTruthy();
    await waitFor(() => expect(api.count(SALES)).toBeGreaterThan(before));
  });

  it('yalnızca CreateAnyDate izni olan listeyi göremez: bağlantı yok, liste ucu hiç çağrılmaz', async () => {
    const api = await render({}, ['Credit.Sale.CreateAnyDate', 'Households.View']);
    await press(/^Veresiye satış\./);
    await screen.findByLabelText('Fiş toplamı (₺)');
    expect(screen.queryByLabelText('Bugünkü satışlarım')).toBeNull();
    expect(api.count(SALES)).toBe(0);
  });
});

describe('Avans ödemesi', () => {
  const PAY_PERMS = ['Advance.Payout', 'Cash.Report.View'];
  const LIST = 'GET /api/advance/requests';
  const CASH = 'GET /api/cash/current';
  const big = advance({
    id: 'big',
    amount: '1250.00',
    status: 'Approved',
    canPay: true,
    expiresAt: '2026-12-17T00:00:00+03:00',
    householdName: 'Büyük Hane',
    memberNo: '3001',
  });
  const small = advance({
    id: 'small',
    amount: '300.00',
    status: 'Approved',
    canPay: true,
    expiresAt: '2026-12-12T00:00:00+03:00',
    householdName: 'Küçük Hane',
    memberNo: '3002',
  });

  async function openPayout(routes: Routes = {}, permissions = PAY_PERMS) {
    const api = await render(
      {
        [LIST]: () => json(200, paged([big, small])),
        [CASH]: () => json(200, cashCurrent()),
        ...routes,
      },
      permissions,
    );
    await press(/^Avans ödemesi\./);
    return api;
  }

  it('onaylı avanslar status=Approved ile istenir; kasa açık ve beklenen nakit üstte yazar', async () => {
    const api = await openPayout();
    expect(await screen.findByText('Kasada beklenen nakit: 1.000,00 ₺')).toBeTruthy();
    expect(await screen.findByText('Büyük Hane')).toBeTruthy();
    expect(screen.getByText('Üye no: 3002')).toBeTruthy();
    expect(screen.getByText('Son ödeme günü: 16.12.2026')).toBeTruthy();
    expect(screen.getByText('Son ödeme günü: 11.12.2026')).toBeTruthy();
    expect(api.of(LIST)[0]!.query.get('status')).toBe('Approved');
  });

  it('nakit yetmeyen avans ödenemez, nedeni ve ne yapılacağı yazılır; yetenin düğmesi açıktır', async () => {
    await openPayout();
    await screen.findByText('Büyük Hane');
    expect(screen.getByText(/Kasadaki nakit bu avans için yetmiyor/)).toBeTruthy();
    expect(screen.getByText(/web panelinden/)).toBeTruthy();
    const bigBtn = await screen.findByLabelText('Öde: Büyük Hane, üye no 3001, 1.250,00 ₺');
    expect(bigBtn.props.accessibilityState?.disabled).toBe(true);
    const smallBtn = await screen.findByLabelText('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
    expect(smallBtn.props.accessibilityState?.disabled).toBeFalsy();
  });

  it('kasa günü açık değilse ödemeden önce nedeni ve web panelini yazar; ödeme kapalı', async () => {
    const api = await openPayout({ [CASH]: () => json(200, cashCurrent(null)) });
    expect(await screen.findByText(/Kasa günü açık değil; avans ödenemez/)).toBeTruthy();
    expect(screen.getByText(/web panelinden/)).toBeTruthy();
    const btn = await screen.findByLabelText('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
    expect(btn.props.accessibilityState?.disabled).toBe(true);
    await press('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
    expect(api.count('POST /api/advance/requests/small/pay')).toBe(0);
  });

  it('önceki günden kalan açık kasa: bugüne ait değil, önce kapatılmalı', async () => {
    await openPayout({
      [CASH]: () => json(200, cashCurrent(cashDay({ businessDate: '2026-12-09' }))),
    });
    expect(await screen.findByText(/09\.12\.2026 tarihli, bugüne ait değil/)).toBeTruthy();
    const btn = await screen.findByLabelText('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
    expect(btn.props.accessibilityState?.disabled).toBe(true);
  });

  it('kasa izni yoksa kasa sorgulanmaz; ödeme sunucuya bırakılır', async () => {
    const api = await openPayout({}, ['Advance.Payout']);
    await screen.findByText('Küçük Hane');
    expect(api.count(CASH)).toBe(0);
    const btn = await screen.findByLabelText('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
    expect(btn.props.accessibilityState?.disabled).toBeFalsy();
  });

  it('ödeme: onay penceresinde hane adı, üye no ve tutar; "Nakit verildi" ile tek istek, avans kimliği sabit; sonra liste ve kasa yenilenir', async () => {
    let paid = false;
    const api = await openPayout({
      [LIST]: () => json(200, paged(paid ? [big] : [big, small])),
      [CASH]: () =>
        json(200, cashCurrent(cashDay({ expectedAmount: paid ? '700.00' : '1000.00' }))),
      'POST /api/advance/requests/small/pay': () => {
        paid = true;
        return json(200, {
          advance: { ...small, status: 'Paid' },
          ledgerEntryId: 'l',
          cashMovementId: 'm',
          cashDayId: 'cd1',
          expectedCashAfter: '700.00',
          alreadyExisted: false,
        });
      },
    });
    await press('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
    expect(await screen.findByText('Nakit verildi mi?')).toBeTruthy();
    expect(screen.getByText(/Küçük Hane, üye no 3002/)).toBeTruthy();
    expect(screen.getByText(/300,00 ₺ nakit teslim edildiyse/)).toBeTruthy();
    expect(api.count('POST /api/advance/requests/small/pay')).toBe(0);
    await press('Nakit verildi');
    expect(await screen.findByText('Ödeme kaydedildi')).toBeTruthy();
    expect(screen.getAllByText(/Kasada beklenen nakit: 700,00 ₺/).length).toBeGreaterThan(0);
    expect(api.count('POST /api/advance/requests/small/pay')).toBe(1);
    const body = api.of('POST /api/advance/requests/small/pay')[0]!.body as {
      clientRequestId: string;
    };
    expect(body.clientRequestId).toMatch(/^[0-9a-f-]{36}$/);
    await press('Tamam');
    await waitFor(() => expect(screen.queryByText('Küçük Hane')).toBeNull());
    expect(await screen.findByText('Kasada beklenen nakit: 700,00 ₺')).toBeTruthy();
  });

  it('ağ hatasında sonuç belirsiz denir; tekrar aynı ödeme kimliğiyle gider', async () => {
    let calls = 0;
    const api = await openPayout({
      'POST /api/advance/requests/small/pay': () =>
        ++calls === 1
          ? (new Error('ağ yok') as unknown as Response)
          : json(200, {
              advance: small,
              ledgerEntryId: 'l',
              cashMovementId: 'm',
              cashDayId: 'cd1',
              expectedCashAfter: '700.00',
              alreadyExisted: true,
            }),
    });
    await press('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
    await press('Nakit verildi');
    const unsure = await screen.findByText(/kaydedilmiş olabilir/);
    expect(unsure.props.children).not.toMatch(/kaydedilmedi/);
    await press('Tamam');
    await press('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
    await press('Nakit verildi');
    expect(await screen.findByText(/daha önce zaten kaydedilmişti/)).toBeTruthy();
    const [a, b] = api
      .of('POST /api/advance/requests/small/pay')
      .map((r) => (r.body as { clientRequestId: string }).clientRequestId);
    expect(b).toBe(a);
  });

  it.each([
    ['cash_day_not_open', /Kasa günü açık değil/, /web panelinden/],
    ['cash_day_stale', /bugüne ait değil/, /web panelinden/],
    ['cash_insufficient', /nakit bu avans için yetmiyor/, /web panelinden/],
    ['advance_expired', /ödeme süresi doldu/, /yeniden talep/],
    ['advance_invalid_state', /durumu değişmiş/, /Liste yenilendi/],
  ])(
    'sunucu hatası %s anlaşılır yazılır, kod görünmez; liste yenilenir',
    async (code, first, second) => {
      const api = await openPayout(
        {
          'POST /api/advance/requests/small/pay': () => problem(409, code, 'ham sunucu metni'),
        },
        ['Advance.Payout'],
      );
      const before = api.count(LIST);
      await press('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
      await press('Nakit verildi');
      expect(await screen.findByText('Ödeme yapılamadı')).toBeTruthy();
      const message = screen.getByText(first);
      expect(message.props.children).toMatch(second);
      expect(screen.queryByText(new RegExp(code))).toBeNull();
      await waitFor(() => expect(api.count(LIST)).toBeGreaterThan(before));
    },
  );

  it('süresi dolmuş avansta ödeme düğmesi yok, "Süresi doldu" yazar', async () => {
    const expired = advance({
      id: 'exp',
      status: 'Approved',
      isExpiredNow: true,
      canPay: false,
      expiresAt: '2026-12-10T00:00:00+03:00',
      householdName: 'Geç Kalan Hane',
    });
    await openPayout({ [LIST]: () => json(200, paged([expired])) });
    expect(await screen.findByText('Geç Kalan Hane')).toBeTruthy();
    expect(screen.getByText('Süresi doldu')).toBeTruthy();
    expect(screen.queryByLabelText(/^Öde:/)).toBeNull();
  });

  it('internet yoksa söyler ve ödeme düğmeleri kapanır; kuyruğa kayıt alınmaz', async () => {
    const api = await openPayout();
    await screen.findByText('Küçük Hane');
    await emitNetInfo(false);
    expect(await screen.findByText(/İnternet yok/)).toBeTruthy();
    const btn = await screen.findByLabelText('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
    expect(btn.props.accessibilityState?.disabled).toBe(true);
    await press('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
    expect(api.count('POST /api/advance/requests/small/pay')).toBe(0);
  });

  it('izin yoksa ekran ödeme yapılamaz der', async () => {
    const api = await render({}, ['Ledger.View.Own']);
    expect(screen.queryByLabelText(/^Avans ödemesi\./)).toBeNull();
    expect(api.count(LIST)).toBe(0);
  });
});
