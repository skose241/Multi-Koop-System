import { act, fireEvent, screen, waitFor } from '@testing-library/react-native';
import { AppState } from 'react-native';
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
import { navigationRef } from '../../navigation/navigationRef';

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => {
  jest.useRealTimers();
  jest.restoreAllMocks();
});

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
const down = () => new Error('ağ yok') as unknown as Response;
const ok = (alreadyExisted = false, over: Record<string, unknown> = {}) =>
  json(200, { sale: creditSale(over), alreadyExisted });
const bodyOf = (api: { of: (k: string) => { body: unknown }[] }, i: number) =>
  api.of(CREATE)[i]!.body as { clientId: string; saleDate: string; description: string | null };

function captureAppState() {
  const handlers: ((s: string) => void)[] = [];
  jest.spyOn(AppState, 'addEventListener').mockImplementation(((
    _: string,
    h: (s: string) => void,
  ) => {
    handlers.push(h);
    return { remove: () => handlers.splice(handlers.indexOf(h), 1) };
  }) as never);
  return () =>
    act(async () => {
      for (const h of [...handlers]) h('active');
    });
}

async function openSale(routes: Routes = {}, permissions = SALE_PERMS) {
  const api = await renderFarmerApp(
    { [HOUSEHOLDS]: households, [SALES]: () => json(200, creditSaleList([])), ...routes },
    { permissions, householdId: null },
  );
  await press(/^Veresiye satış\./);
  await screen.findByLabelText('Fiş toplamı (₺)');
  return api;
}

async function fill(amount = '320,50', receipt = 'F-1', description = '') {
  await typeInto('Hane ara', 'Komşu');
  await press('Seç: Komşu Hane, üye no 2002');
  await typeInto('Fiş toplamı (₺)', amount);
  await typeInto('Fiş no (örnek: 1712-01)', receipt);
  if (description) await typeInto('Açıklama (isteğe bağlı)', description);
}
const toSummary = async () => {
  await press('Devam');
  await screen.findByText('Satış özeti');
};

describe('Veresiye: sonucu belirsiz gönderimde çift borç koruması', () => {
  it('belirsiz hata + gece yarısı: tarih "Devam"da sabitlenir, kimlik aynı kalır', async () => {
    jest.setSystemTime(new Date('2026-12-10T20:50:00Z')); // 23:50 Türkiye
    const activate = captureAppState();
    let calls = 0;
    const api = await openSale({ [CREATE]: () => (++calls === 1 ? down() : ok(true)) });
    await fill();
    await toSummary();
    expect(screen.getByText('10.12.2026')).toBeTruthy();
    await press('Kaydet');
    await screen.findByText(/Satış kaydedilmiş olabilir/);
    // Gece yarısı geçti; uygulama öne geldi ("bugün" 11.12 oldu).
    jest.setSystemTime(new Date('2026-12-10T21:10:00Z'));
    await activate();
    expect(screen.getByText('10.12.2026')).toBeTruthy(); // özet kaymadı
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(2));
    expect(bodyOf(api, 1).saleDate).toBe('2026-12-10');
    expect(bodyOf(api, 1).clientId).toBe(bodyOf(api, 0).clientId);
  });

  it('form seçimi gece yarısında sessizce başka güne kaymaz', async () => {
    jest.setSystemTime(new Date('2026-12-10T20:50:00Z'));
    const activate = captureAppState();
    const api = await openSale({ [CREATE]: () => ok() });
    await fill();
    jest.setSystemTime(new Date('2026-12-10T21:10:00Z'));
    await activate();
    // 10.12 artık "Dün"; seçili olan hâlâ 10.12.
    expect(screen.getByLabelText('Dün, 10.12.2026, seçili')).toBeTruthy();
    await toSummary();
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(1));
    expect(bodyOf(api, 0).saleDate).toBe('2026-12-10');
  });

  it('yalnızca açıklama ya da tarih değişince AYNI kimlik; tutar değişince yeni kimlik', async () => {
    let calls = 0;
    const api = await openSale({ [CREATE]: () => (++calls <= 3 ? down() : ok()) });
    await fill('100', 'F-1');
    await toSummary();
    await press('Kaydet');
    await screen.findByText(/Satış kaydedilmiş olabilir/);
    await press('Düzelt');
    await typeInto('Açıklama (isteğe bağlı)', 'Yem');
    await press('Dün, 09.12.2026');
    await toSummary();
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(2));
    expect(bodyOf(api, 1).clientId).toBe(bodyOf(api, 0).clientId);
    expect(bodyOf(api, 1)).toMatchObject({ saleDate: '2026-12-09', description: 'Yem' });
    // Fiş no yazımı sunucudaki normalleştirmeyle aynı sayılır (büyük/küçük harf, fazla boşluk).
    await press('Düzelt');
    await typeInto('Fiş no (örnek: 1712-01)', '  f-1 ');
    await toSummary();
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(3));
    expect(bodyOf(api, 2).clientId).toBe(bodyOf(api, 0).clientId);
    // Tutar değişti: yeni kimlik.
    await press('Düzelt');
    await typeInto('Fiş toplamı (₺)', '110');
    await toSummary();
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(4));
    expect(bodyOf(api, 3).clientId).not.toBe(bodyOf(api, 0).clientId);
  });

  it('ekrandan çıkıp dönünce de belirsiz gönderimin kimliği korunur', async () => {
    let calls = 0;
    const api = await openSale({ [CREATE]: () => (++calls === 1 ? down() : ok(true)) });
    await fill();
    await toSummary();
    await press('Kaydet');
    await screen.findByText(/Satış kaydedilmiş olabilir/);
    await act(async () => navigationRef.navigate('Home'));
    await press(/^Veresiye satış\./);
    await fill();
    await toSummary();
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(2));
    expect(bodyOf(api, 1).clientId).toBe(bodyOf(api, 0).clientId);
  });

  it.each([
    ['502 ara sunucu', () => new Response('<html>Bad Gateway</html>', { status: 502 })],
    ['gövdesiz 500', () => new Response(null, { status: 500 })],
    ['503', () => new Response(null, { status: 503 })],
  ])('%s yanıtı da belirsizdir: kimlik korunur', async (_name, reply) => {
    let calls = 0;
    const api = await openSale({ [CREATE]: () => (++calls === 1 ? reply() : ok()) });
    await fill();
    await toSummary();
    await press('Kaydet');
    await screen.findByText(/Satış kaydedilmiş olabilir/);
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(2));
    expect(bodyOf(api, 1).clientId).toBe(bodyOf(api, 0).clientId);
  });

  it('belirsiz sonuçtan sonra tekrar deneme istek sınırına takılırsa kimlik yine korunur', async () => {
    let calls = 0;
    const api = await openSale({
      [CREATE]: () =>
        ++calls === 1 ? down() : calls === 2 ? problem(429, 'rate_limited', 'Bekleyin') : ok(true),
    });
    await fill();
    await toSummary();
    for (let i = 1; i <= 3; i++) {
      await press('Kaydet');
      await waitFor(() => expect(api.count(CREATE)).toBe(i));
    }
    await screen.findByText(/yeni kayıt YAZILMADI/);
    expect(bodyOf(api, 1).clientId).toBe(bodyOf(api, 0).clientId);
    expect(bodyOf(api, 2).clientId).toBe(bodyOf(api, 0).clientId);
  });

  it('kayıtlı satış bu arada iptal edilmişse bu açıkça yazılır', async () => {
    let calls = 0;
    await openSale({
      [CREATE]: () => (++calls === 1 ? down() : ok(true, { isCancelled: true })),
    });
    await fill();
    await toSummary();
    await press('Kaydet');
    await screen.findByText(/Satış kaydedilmiş olabilir/);
    await press('Kaydet');
    expect(await screen.findByText(/Kayıtlı satış iptal edilmiş/)).toBeTruthy();
  });

  it('uygulamanın kendi hatası (internal_error) belirsiz diye gösterilmez ama kimlik korunur', async () => {
    let calls = 0;
    const api = await openSale({
      [CREATE]: () => (++calls === 1 ? problem(500, 'internal_error', 'Beklenmeyen hata') : ok()),
    });
    await fill();
    await toSummary();
    await press('Kaydet');
    await screen.findByText(/Sunucuda bir sorun oluştu/);
    expect(screen.queryByText(/kaydedilmiş olabilir/)).toBeNull();
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(2));
    expect(bodyOf(api, 1).clientId).toBe(bodyOf(api, 0).clientId);
  });

  it('belirsizlik mesajı: liste izni varsa "Bugünkü satışlarım"a bak der, yoksa bu cümle çıkmaz', async () => {
    await openSale({ [CREATE]: () => down() });
    await fill();
    await toSummary();
    await press('Kaydet');
    expect(await screen.findByText(/önce "Bugünkü satışlarım"a bakın/)).toBeTruthy();
    expect(screen.getByText(/tekrar basmak güvenlidir/)).toBeTruthy();
  });

  it('liste izni yoksa (yalnızca CreateAnyDate) belirsizlik mesajında liste cümlesi yok', async () => {
    await openSale({ [CREATE]: () => down() }, ['Credit.Sale.CreateAnyDate', 'Households.View']);
    await fill();
    await toSummary();
    await press('Kaydet');
    const text = await screen.findByText(/tekrar basmak güvenlidir/);
    expect(text.props.children).not.toMatch(/Bugünkü satışlarım/);
  });

  it('alreadyExisted: yeni kayıt OLMADIĞI yazılır, kimlik silinir; gerçek ikinci satış yeni kimlikle yazılır', async () => {
    let calls = 0;
    const api = await openSale({
      [CREATE]: () =>
        ++calls === 1 ? down() : calls === 2 ? ok(true, { saleDate: '2026-12-09' }) : ok(),
    });
    await fill();
    await toSummary();
    await press('Kaydet');
    await screen.findByText(/Satış kaydedilmiş olabilir/);
    await press('Kaydet');
    expect(await screen.findByText(/yeni kayıt YAZILMADI/)).toBeTruthy();
    expect(screen.getByText(/Kayıtlı satışın tarihi: 09\.12\.2026/)).toBeTruthy();
    expect(screen.getByText('Bu ayrı bir satışsa yeniden girin.')).toBeTruthy();
    // Aynı bilgilerle gerçek ikinci satış.
    await fill();
    await toSummary();
    await press('Kaydet');
    await waitFor(() => expect(api.count(CREATE)).toBe(3));
    expect(bodyOf(api, 2).clientId).not.toBe(bodyOf(api, 0).clientId);
  });
});

describe('Çiftçi avans talebi: internetsizken', () => {
  it('istek hiç çıkmaz, "gönderilmiş olabilir" denmez, internet olmadığı söylenir', async () => {
    const api = await renderFarmerApp(
      {
        'GET /api/advance/requests': () => json(200, paged([])),
        'GET /api/ledger/households/h1/balance': () =>
          json(404, { status: 404, code: 'not_found' }),
        'POST /api/advance/requests': () =>
          json(200, { request: advance(), alreadyExisted: false }),
      },
      { permissions: ['Advance.Request.Own'] },
    );
    await press(/^Avans\. /);
    await typeInto('Tutar (₺)', '500');
    await press('Devam');
    await emitNetInfo(false);
    await press('Talebi gönder');
    expect(
      await screen.findByText('İnternet yok. Talep gönderilmedi. Bağlantı gelince tekrar deneyin.'),
    ).toBeTruthy();
    expect(screen.queryByText(/gönderilmiş olabilir/)).toBeNull();
    expect(api.count('POST /api/advance/requests')).toBe(0);
  });
});

describe('Çalışan onay penceresi: internet giderse', () => {
  const PAY = 'POST /api/advance/requests/small/pay';
  const small = advance({
    id: 'small',
    amount: '300.00',
    status: 'Approved',
    canPay: true,
    expiresAt: '2026-12-12T00:00:00+03:00',
    householdName: 'Küçük Hane',
    memberNo: '3002',
  });

  it('avans ödeme penceresi sessizce kapanmaz: "İnternet yok, işlem yapılmadı" der', async () => {
    const api = await renderFarmerApp(
      { 'GET /api/advance/requests': () => json(200, paged([small])), [PAY]: () => json(500) },
      { permissions: ['Advance.Payout'], householdId: null },
    );
    await press(/^Avans ödemesi\./);
    await press('Öde: Küçük Hane, üye no 3002, 300,00 ₺');
    await screen.findByText('Nakit verildi mi?');
    await emitNetInfo(false);
    expect(
      await screen.findByText('İnternet yok, işlem yapılmadı. Bağlantı gelince tekrar deneyin.'),
    ).toBeTruthy();
    await press('Nakit verildi');
    expect(screen.getByText('Nakit verildi mi?')).toBeTruthy(); // pencere açık
    expect(api.count(PAY)).toBe(0);
  });

  it('satış iptali: pencere açık kalır, yazılan gerekçe kaybolmaz; bağlantı gelince aynı gerekçeyle gider', async () => {
    const CANCEL = 'POST /api/shop/credit-sales/s1/cancel';
    const api = await renderFarmerApp(
      {
        [SALES]: () => json(200, creditSaleList([creditSale()])),
        [CANCEL]: () => json(200, creditSale({ isCancelled: true })),
      },
      { permissions: SALE_PERMS, householdId: null },
    );
    await press(/^Veresiye satış\./);
    await press('Bugünkü satışlarım');
    await press('İptal et: Komşu Hane, 320,50 ₺');
    await typeInto('Gerekçe', 'Yanlış fiş girildi');
    await emitNetInfo(false);
    expect(await screen.findByText(/İnternet yok, işlem yapılmadı/)).toBeTruthy();
    await press('Satışı iptal et');
    expect(api.count(CANCEL)).toBe(0);
    expect(screen.getByText('Satış iptal edilsin mi?')).toBeTruthy();
    expect((await screen.findByLabelText('Gerekçe')).props.value).toBe('Yanlış fiş girildi');
    await emitNetInfo(true);
    await press('Satışı iptal et');
    await waitFor(() => expect(api.count(CANCEL)).toBe(1));
    expect(api.of(CANCEL)[0]!.body).toEqual({ reason: 'Yanlış fiş girildi' });
  });
});

describe('Avans ödemesi: kasa bayatlığı', () => {
  const LIST = 'GET /api/advance/requests';
  const CASH = 'GET /api/cash/current';
  const PAY = 'POST /api/advance/requests/small/pay';
  const small = advance({
    id: 'small',
    amount: '300.00',
    status: 'Approved',
    canPay: true,
    expiresAt: '2026-12-12T00:00:00+03:00',
    householdName: 'Küçük Hane',
    memberNo: '3002',
  });
  const PAY_BTN = 'Öde: Küçük Hane, üye no 3002, 300,00 ₺';

  async function open(cash: () => Response | Promise<Response>) {
    const api = await renderFarmerApp(
      { [LIST]: () => json(200, paged([small])), [CASH]: cash },
      { permissions: ['Advance.Payout', 'Cash.Report.View'], householdId: null },
    );
    await press(/^Avans ödemesi\./);
    await screen.findByText('Küçük Hane');
    return api;
  }

  it('kasa kapalıyken web panelinden açılınca "Kasayı yeniden kontrol et" ile ödeme açılır; düğme kilidi o ana dek kalır', async () => {
    let isOpen = false;
    const api = await open(() => json(200, cashCurrent(isOpen ? cashDay() : null)));
    expect(await screen.findByText(/Kasa günü açık değil/)).toBeTruthy();
    expect((await screen.findByLabelText(PAY_BTN)).props.accessibilityState?.disabled).toBe(true);
    isOpen = true;
    const before = api.count(CASH);
    await press('Kasayı yeniden kontrol et');
    await waitFor(() => expect(api.count(CASH)).toBe(before + 1));
    expect(await screen.findByText('Kasada beklenen nakit: 1.000,00 ₺')).toBeTruthy();
    expect((await screen.findByLabelText(PAY_BTN)).props.accessibilityState?.disabled).toBeFalsy();
    expect(screen.queryByLabelText('Kasayı yeniden kontrol et')).toBeNull();
  });

  it('aşağı çekince kasa sorgusu da yenilenir', async () => {
    let isOpen = false;
    const api = await open(() => json(200, cashCurrent(isOpen ? cashDay() : null)));
    await screen.findByText(/Kasa günü açık değil/);
    isOpen = true;
    const before = api.count(CASH);
    const list = screen.getByTestId('infinite-list');
    await act(async () => {
      await list.props.refreshControl.props.onRefresh();
    });
    await waitFor(() => expect(api.count(CASH)).toBeGreaterThan(before));
    expect(await screen.findByText('Kasada beklenen nakit: 1.000,00 ₺')).toBeTruthy();
  });

  it('nakit yetmiyorken de yeniden kontrol düğmesi vardır; kasaya giriş yapılınca ödeme açılır', async () => {
    let amount = '100.00';
    await open(() => json(200, cashCurrent(cashDay({ expectedAmount: amount }))));
    expect(await screen.findByText(/Kasadaki nakit bu avans için yetmiyor/)).toBeTruthy();
    amount = '900.00';
    await press('Kasayı yeniden kontrol et');
    await waitFor(() =>
      expect(screen.queryByText(/Kasadaki nakit bu avans için yetmiyor/)).toBeNull(),
    );
  });

  it('yenileme başarısızsa eski "kapalı" bilgisi ödemeyi kilitlemez: durum bilinmiyor sayılır, sunucuya bırakılır', async () => {
    let fail = false;
    const api = await open(() =>
      fail ? (new Error('ağ yok') as unknown as Response) : json(200, cashCurrent(null)),
    );
    expect((await screen.findByLabelText(PAY_BTN)).props.accessibilityState?.disabled).toBe(true);
    fail = true;
    await press('Kasayı yeniden kontrol et');
    expect(await screen.findByText(/Kasanın durumu alınamadı/)).toBeTruthy();
    await waitFor(async () =>
      expect(
        (await screen.findByLabelText(PAY_BTN)).props.accessibilityState?.disabled,
      ).toBeFalsy(),
    );
    expect(screen.queryByText(/Kasa günü açık değil/)).toBeNull();
    expect(screen.getByLabelText('Kasayı yeniden kontrol et')).toBeTruthy(); // tekrar denenebilir
    expect(api.count(PAY)).toBe(0);
  });
});

describe('Bugünkü satışlarım: sayfa sınırı', () => {
  it('20 sayfa sınırına takılırsa toplam tam gibi yazılmaz', async () => {
    const api = await renderFarmerApp(
      {
        [SALES]: (req) => {
          const page = Number(req.query.get('page') ?? 1);
          return json(200, {
            page: { items: [creditSale({ id: `s${page}` })], page, pageSize: 1, totalCount: 1000 },
            activeCount: 1000,
            activeTotal: '0.00',
          });
        },
      },
      { permissions: SALE_PERMS, householdId: null },
    );
    await press(/^Veresiye satış\./);
    await press('Bugünkü satışlarım');
    expect(await screen.findByText(/Liste çok uzun; tamamı yüklenemedi/)).toBeTruthy();
    await waitFor(() => expect(api.count(SALES)).toBe(20));
    expect(screen.queryByText(/satış, toplam/)).toBeNull();
  });

  it('tamamı yüklendiyse toplam yazılır, uyarı yoktur', async () => {
    await renderFarmerApp(
      { [SALES]: () => json(200, creditSaleList([creditSale()])) },
      { permissions: SALE_PERMS, householdId: null },
    );
    await press(/^Veresiye satış\./);
    await press('Bugünkü satışlarım');
    expect(await screen.findByText('1 satış, toplam 320,50 ₺')).toBeTruthy();
    expect(screen.queryByText(/Liste çok uzun/)).toBeNull();
    void fireEvent;
  });
});
