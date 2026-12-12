import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { turkeyToday } from '../../lib/turkeyTime';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs, problem } from '../../test/session';
import {
  APPROVED,
  CASHIER,
  T,
  UUID,
  advance,
  cashDay,
  delay,
  mockAdvanceList,
  mockCurrent,
  movement,
  paged,
} from './testData';

const openDay = (over: Record<string, unknown> = {}, movements: unknown[] = []) => ({
  day: cashDay({ businessDate: turkeyToday(), ...over }),
  movements,
});

const payable = advance({ ...APPROVED, canPay: true, canCancel: true });

describe('Kasa: gün aç', () => {
  it('açık gün yoksa Gün aç; önceki kapanış öneri olarak dolu gelir ve fark gösterilir', async () => {
    loginAs(CASHIER);
    mockCurrent(null, '1250.50');
    mockAdvanceList([]);
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/cash/days/open`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json(openDay());
      }),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Gün aç' }, T));
    const dialog = await screen.findByRole('dialog');
    const input = within(dialog).getByLabelText('Açılış tutarı');
    expect(input).toHaveValue('1.250,50');
    expect(within(dialog).getByText(/Önceki kapanış sayımı/)).toBeInTheDocument();
    expect(within(dialog).getByText('Fark yok')).toBeInTheDocument();

    await user.clear(input);
    await user.type(input, '1.200');
    expect(await within(dialog).findByText('Kasada eksik')).toBeInTheDocument();
    expect(within(dialog).getByText('-50,50 TL')).toBeInTheDocument();
    expect(within(dialog).getByText(/Fark engel değildir/)).toBeInTheDocument();

    await user.click(within(dialog).getByRole('button', { name: 'Günü aç' }));
    await waitFor(() => expect(bodies).toEqual([{ openingAmount: '1200', note: null }]), T);
  });

  it('gün aç çift tıklamada tek istek gönderir', async () => {
    loginAs(CASHIER);
    mockCurrent(null, null);
    mockAdvanceList([]);
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/cash/days/open`, async () => {
        posts++;
        await delay();
        return HttpResponse.json(openDay());
      }),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Gün aç' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Açılış tutarı'), '500');
    await user.dblClick(within(dialog).getByRole('button', { name: 'Günü aç' }));
    await new Promise((r) => setTimeout(r, 700));
    expect(posts).toBe(1);
  });

  it('cash_day_already_open anlaşılır mesaj verir', async () => {
    loginAs(CASHIER);
    mockCurrent(null, null);
    mockAdvanceList([]);
    server.use(
      http.post(`${API_URL}/api/cash/days/open`, () => problem(409, 'cash_day_already_open')),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Gün aç' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Açılış tutarı'), '0');
    await user.click(within(dialog).getByRole('button', { name: 'Günü aç' }));
    expect(
      await within(dialog).findByText(/Zaten açık bir kasa günü var/, {}, T),
    ).toBeInTheDocument();
  });
});

describe('Kasa: açık gün, hareketler, kapanış', () => {
  it('beklenen nakit ve hareketler görünür', async () => {
    loginAs(CASHIER);
    mockCurrent(
      openDay({ expectedAmount: '1100.00', manualInTotal: '100.00', movementCount: 1 }, [
        movement(),
        movement({
          id: 'm-2',
          type: 'AdvancePayout',
          direction: 'Out',
          amount: '500.00',
          description: null,
          advanceMemberNo: '1001',
          advanceHouseholdName: 'Yılmaz Hanesi',
        }),
      ]),
    );
    mockAdvanceList([]);
    renderApp('/kasa');
    expect(await screen.findByText('1.100,00 TL', {}, T)).toBeInTheDocument();
    expect(screen.getByText('Bozuk para')).toBeInTheDocument();
    expect(screen.getByText('1001 · Yılmaz Hanesi')).toBeInTheDocument();
    expect(screen.getByText('+100,00 TL')).toBeInTheDocument();
    expect(screen.getByText('-500,00 TL')).toBeInTheDocument();
  });

  it('gün sonu kapanış: sayılan girilince fark (eksik/fazla/yok) gösterilir; sunucu farkı kapanış sonrası görünür', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay({ expectedAmount: '1100.00' }));
    mockAdvanceList([]);
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/cash/days/d-1/close`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json({
          day: cashDay({
            businessDate: turkeyToday(),
            status: 'Closed',
            expectedAmount: '1100.00',
            countedAmount: '1095.50',
            difference: '-4.50',
            closedByName: 'Kasiyer',
            closedAt: '2026-12-12T15:00:00Z',
          }),
          movements: [],
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Günü kapat' }, T));
    const dialog = await screen.findByRole('dialog');
    const counted = within(dialog).getByLabelText('Sayılan tutar');

    await user.type(counted, '1.095,50');
    const diff = await within(dialog).findByTestId('close-difference');
    expect(diff).toHaveTextContent('Kasada eksik');
    expect(diff).toHaveTextContent('-4,50 TL');
    expect(within(dialog).getByText(/Fark olsa da gün kapanır/)).toBeInTheDocument();

    await user.clear(counted);
    await user.type(counted, '1.100');
    expect(await within(dialog).findByText('Fark yok')).toBeInTheDocument();
    await user.clear(counted);
    await user.type(counted, '1.101,25');
    expect(
      within(await within(dialog).findByTestId('close-difference')).getByText('Kasada fazla'),
    ).toBeInTheDocument();

    await user.clear(counted);
    await user.type(counted, '1.095,50');
    await user.click(within(dialog).getByRole('button', { name: 'Günü kapat' }));
    await waitFor(() => expect(bodies).toEqual([{ countedAmount: '1095.50', note: null }]), T);
    const summary = (await screen.findByText(/Kasa günü kapandı/, {}, T)).closest(
      '.ant-alert',
    ) as HTMLElement;
    expect(within(summary).getByText('Kasada eksik')).toBeInTheDocument();
    expect(within(summary).getByText('-4,50 TL')).toBeInTheDocument();
  });

  it('sayılan tutar boşsa kapanmaz', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay());
    mockAdvanceList([]);
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/cash/days/d-1/close`, () => {
        posts++;
        return HttpResponse.json({});
      }),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Günü kapat' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Günü kapat' }));
    expect(await within(dialog).findByText('Tutar girin.')).toBeInTheDocument();
    expect(posts).toBe(0);
  });

  it('önceki gün kapanmamışsa uyarı ve kapatma eylemi; yeni hareket engelli', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay({ businessDate: '2026-12-01' }));
    mockAdvanceList([]);
    const user = userEvent.setup();
    renderApp('/kasa');
    expect(
      await screen.findByText(
        /Önceki kasa günü kapanmamış \(01\.12\.2026\); önce o günü kapatın\./,
        {},
        T,
      ),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Elle giriş/ })).toBeDisabled();
    const buttons = screen.getAllByRole('button', { name: 'Günü kapat' });
    await user.click(buttons[0]!);
    expect(await screen.findByRole('dialog')).toBeInTheDocument();
  });
});

describe('Kasa: elle hareket', () => {
  it('açıklama zorunlu; cash_insufficient mesajı; hata sonrası aynı UUID, başarıda yenilenir', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay({ expectedAmount: '50.00' }));
    mockAdvanceList([]);
    const bodies: Record<string, unknown>[] = [];
    server.use(
      http.post(`${API_URL}/api/cash/movements`, async ({ request }) => {
        bodies.push((await request.json()) as Record<string, unknown>);
        if (bodies.length === 1) return problem(409, 'cash_insufficient');
        return HttpResponse.json(
          {
            movement: movement({ type: 'ManualOut', direction: 'Out' }),
            alreadyExisted: false,
            expectedAmount: '0.00',
          },
          { status: 201 },
        );
      }),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: /Elle giriş/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByText('Kasadan çıkış'));
    await user.type(within(dialog).getByLabelText('Tutar'), '75');
    await user.click(within(dialog).getByRole('button', { name: /Kaydet/ }));
    expect(
      await within(dialog).findByText('Açıklama zorunludur (3-300 karakter).'),
    ).toBeInTheDocument();
    expect(bodies).toHaveLength(0);

    await user.type(within(dialog).getByLabelText('Açıklama'), 'Çay parası');
    await user.click(within(dialog).getByRole('button', { name: /Kaydet/ }));
    expect(await within(dialog).findByText(/yetersiz/, {}, T)).toBeInTheDocument();

    const amount = within(dialog).getByLabelText('Tutar');
    await user.clear(amount);
    await user.type(amount, '50');
    await user.click(await within(dialog).findByRole('button', { name: /Kaydet/ }, T));
    await waitFor(() => expect(bodies).toHaveLength(2), T);
    expect(bodies[0]!.clientId).toMatch(UUID);
    expect(bodies[1]!.clientId).toBe(bodies[0]!.clientId);
    expect(bodies[1]).toMatchObject({ type: 'ManualOut', amount: '50', description: 'Çay parası' });
  });

  it('çift tıklama tek istek gönderir', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay());
    mockAdvanceList([]);
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/cash/movements`, async () => {
        posts++;
        await delay();
        return HttpResponse.json(
          { movement: movement(), alreadyExisted: false, expectedAmount: '1100.00' },
          { status: 201 },
        );
      }),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: /Elle giriş/ }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Tutar'), '10');
    await user.type(within(dialog).getByLabelText('Açıklama'), 'Bozuk para');
    await user.dblClick(within(dialog).getByRole('button', { name: /Kaydet/ }));
    await new Promise((r) => setTimeout(r, 700));
    expect(posts).toBe(1);
  });
});

describe('Kasa: onaylı avans ödemesi', () => {
  it('liste yalnızca onaylıları ister; ödeme penceresi tutarı ve son ödeme gününü gösterir; clientRequestId gider', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay({ expectedAmount: '5000.00' }));
    const urls: URL[] = [];
    mockAdvanceList([payable, advance({ id: 'a-2', ...APPROVED, canPay: false })], (u) =>
      urls.push(u),
    );
    const bodies: unknown[] = [];
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/pay`, async ({ request }) => {
        bodies.push(await request.json());
        return HttpResponse.json({
          advance: advance({ status: 'Paid' }),
          ledgerEntryId: 'e-1',
          cashMovementId: 'm-1',
          cashDayId: 'd-1',
          expectedCashAfter: '-1500.00',
          alreadyExisted: false,
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Öde' }, T));
    expect(urls[0]!.searchParams.get('status')).toBe('Approved');
    expect(screen.getAllByRole('button', { name: 'Öde' })).toHaveLength(1); // canPay false olana yok
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('2.500,00 TL')).toBeInTheDocument();
    expect(within(dialog).getByText('19.12.2026 gün sonuna kadar')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: /Ödemeyi yap/ }));
    await waitFor(() => expect(bodies).toHaveLength(1), T);
    expect((bodies[0] as { clientRequestId: string }).clientRequestId).toMatch(UUID);
  });

  it('zayıf ağ: hata sonrası tekrar aynı clientRequestId ile gider; alreadyExisted bilgisi gösterilir', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay({ expectedAmount: '5000.00' }));
    mockAdvanceList([payable]);
    const ids: string[] = [];
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/pay`, async ({ request }) => {
        ids.push(((await request.json()) as { clientRequestId: string }).clientRequestId);
        if (ids.length === 1) return problem(500, 'internal_error');
        return HttpResponse.json({
          advance: advance({ status: 'Paid' }),
          ledgerEntryId: 'e-1',
          cashMovementId: 'm-1',
          cashDayId: 'd-1',
          expectedCashAfter: '0.00',
          alreadyExisted: true,
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Öde' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: /Ödemeyi yap/ }));
    expect(await within(dialog).findByText(/Sunucu bir hata/, {}, T)).toBeInTheDocument();

    // Aynı pencerede tekrar: aynı kimlik.
    await user.click(await within(dialog).findByRole('button', { name: /Ödemeyi yap/ }, T));
    await waitFor(() => expect(ids).toHaveLength(2), T);
    expect(ids[1]).toBe(ids[0]);
    expect(
      await screen.findByText(/daha önce zaten kaydedilmişti; ikinci kez/, {}, T),
    ).toBeInTheDocument();
  });

  it('çift tıklama tek istek gönderir', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay({ expectedAmount: '5000.00' }));
    mockAdvanceList([payable]);
    let posts = 0;
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/pay`, async () => {
        posts++;
        await delay();
        return HttpResponse.json({
          advance: advance({ status: 'Paid' }),
          ledgerEntryId: 'e-1',
          cashMovementId: 'm-1',
          cashDayId: 'd-1',
          expectedCashAfter: '0.00',
          alreadyExisted: false,
        });
      }),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Öde' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.dblClick(within(dialog).getByRole('button', { name: /Ödemeyi yap/ }));
    await new Promise((r) => setTimeout(r, 700));
    expect(posts).toBe(1);
  });

  it('cash_day_stale: "Önceki kasa günü kapanmamış; önce o günü kapatın" ve kapatma eylemi', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay({ expectedAmount: '5000.00' }));
    mockAdvanceList([payable]);
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/pay`, () => problem(409, 'cash_day_stale')),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Öde' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: /Ödemeyi yap/ }));
    expect(
      await within(dialog).findByText('Önceki kasa günü kapanmamış; önce o günü kapatın.', {}, T),
    ).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Önceki günü kapat' }));
    // ödeme penceresi kapanır, kapanış penceresi açılır
    expect(await screen.findByLabelText('Sayılan tutar', {}, T)).toBeInTheDocument();
  });

  it('cash_day_not_open: gün açma yönlendirmesi', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay({ expectedAmount: '5000.00' }));
    mockAdvanceList([payable]);
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/pay`, () => problem(409, 'cash_day_not_open')),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Öde' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: /Ödemeyi yap/ }));
    expect(
      await within(dialog).findByText('Açık kasa günü yok. Önce kasa gününü açın.', {}, T),
    ).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Gün aç' }));
    expect(await screen.findByLabelText('Açılış tutarı', {}, T)).toBeInTheDocument();
  });

  it('ödeme izni olmayan kasa kullanıcısı ödeme listesini görmez', async () => {
    loginAs(['Cash.Day.Manage', 'Cash.Movement.Create']);
    mockCurrent(openDay({ expectedAmount: '5000.00' }));
    renderApp('/kasa');
    await screen.findByText(/Açık kasa günü/, {}, T);
    expect(screen.queryByText('Ödenecek onaylı avanslar')).toBeNull();
  });
});

describe('Kasa raporları', () => {
  it('gün listesi farkları gösterir; gün ayrıntısı özet ve hareketleri verir', async () => {
    loginAs(['Cash.Report.View']);
    const closed = cashDay({
      id: 'd-9',
      status: 'Closed',
      businessDate: '2026-12-10',
      openingAmount: '980.00',
      previousClosingAmount: '1000.00',
      openingDifference: '-20.00',
      advancePayoutsTotal: '500.00',
      advanceReversalsTotal: '200.00',
      manualInTotal: '50.00',
      manualOutTotal: '30.00',
      expectedAmount: '700.00',
      countedAmount: '705.00',
      difference: '5.00',
      closedByName: 'Kasiyer',
      closedAt: '2026-12-10T15:00:00Z',
    });
    server.use(
      http.get(`${API_URL}/api/cash/days`, () => HttpResponse.json(paged([closed]))),
      http.get(`${API_URL}/api/cash/days/d-9`, () =>
        HttpResponse.json({
          day: closed,
          movements: [
            movement({
              id: 'm-5',
              type: 'AdvanceReversal',
              advanceMemberNo: '1001',
              advanceHouseholdName: 'Yılmaz Hanesi',
              description: 'Avans ödemesi geri alındı',
              amount: '200.00',
            }),
          ],
        }),
      ),
    );
    const user = userEvent.setup();
    renderApp('/kasa/raporlar');
    const link = await screen.findByRole('link', { name: /10\.12\.2026/ }, T);
    expect(screen.getByText('Kasada fazla')).toBeInTheDocument();
    expect(screen.getByText('Kasada eksik')).toBeInTheDocument(); // açılış farkı
    await user.click(link);
    expect(
      await screen.findByText('Açılış farkı (önceki kapanışa göre)', {}, T),
    ).toBeInTheDocument();
    expect(screen.getByText('Kapanış farkı (sayılan - beklenen)')).toBeInTheDocument();
    expect(
      screen.getByText('Avans ödemesi geri alındı', { selector: '.ant-tag' }),
    ).toBeInTheDocument();
    expect(screen.getByText('1001 · Yılmaz Hanesi')).toBeInTheDocument();
  });

  it('yalnızca rapor izni olan kasayı işletemez', async () => {
    loginAs(['Cash.Report.View']);
    renderApp('/kasa');
    expect(await screen.findByText('Erişim yetkiniz yok', {}, T)).toBeInTheDocument();
  });
});

describe('Kasa: yetersiz nakit ve durum yenileme', () => {
  it('beklenen nakit avans tutarından azsa ödeme düğmesi devre dışı ve açıklama gösterilir', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay({ expectedAmount: '1000.00' })); // avans 2.500
    mockAdvanceList([payable]);
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Öde' }, T));
    const dialog = await screen.findByRole('dialog');
    expect(
      within(dialog).getByText('Kasada görünen nakit yetersiz; önce kasaya giriş hareketi yapın.'),
    ).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: /Ödemeyi yap/ })).toBeDisabled();
  });

  it('nakit yeterliyse (tam eşit dahil) düğme etkin', async () => {
    loginAs(CASHIER);
    mockCurrent(openDay({ expectedAmount: '2500.00' }));
    mockAdvanceList([payable]);
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Öde' }, T));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByRole('button', { name: /Ödemeyi yap/ })).toBeEnabled();
  });

  it('sunucu yine de cash_insufficient dönerse aynı mesaj gösterilir ve kasa verisi yenilenir', async () => {
    loginAs(CASHIER);
    let currents = 0;
    server.use(
      http.get(`${API_URL}/api/cash/current`, () => {
        currents++;
        return HttpResponse.json({
          open: openDay({ expectedAmount: '5000.00' }),
          suggestedOpeningAmount: null,
        });
      }),
    );
    mockAdvanceList([payable]);
    server.use(
      http.post(`${API_URL}/api/advance/requests/a-1/pay`, () => problem(409, 'cash_insufficient')),
    );
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Öde' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: /Ödemeyi yap/ }));
    expect(
      await within(dialog).findByText(
        'Kasada görünen nakit yetersiz; önce kasaya giriş hareketi yapın.',
        {},
        T,
      ),
    ).toBeInTheDocument();
    await waitFor(() => expect(currents).toBeGreaterThan(1), T);
  });

  it.each([
    ['cash_day_not_open', 'pay'],
    ['cash_day_stale', 'pay'],
  ])('%s sonrası kasa verisi yenilenir', async (code) => {
    loginAs(CASHIER);
    let currents = 0;
    server.use(
      http.get(`${API_URL}/api/cash/current`, () => {
        currents++;
        return HttpResponse.json({
          open: openDay({ expectedAmount: '5000.00' }),
          suggestedOpeningAmount: null,
        });
      }),
    );
    mockAdvanceList([payable]);
    server.use(http.post(`${API_URL}/api/advance/requests/a-1/pay`, () => problem(409, code)));
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Öde' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: /Ödemeyi yap/ }));
    await waitFor(() => expect(currents).toBeGreaterThan(1), T);
  });

  it('gün kapatırken cash_day_not_open (zaten kapalı) gelirse kasa verisi yenilenir', async () => {
    loginAs(CASHIER);
    let currents = 0;
    server.use(
      http.get(`${API_URL}/api/cash/current`, () => {
        currents++;
        return HttpResponse.json({ open: openDay(), suggestedOpeningAmount: null });
      }),
      http.post(`${API_URL}/api/cash/days/d-1/close`, () => problem(409, 'cash_day_not_open')),
    );
    mockAdvanceList([]);
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Günü kapat' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Sayılan tutar'), '1000');
    await user.click(within(dialog).getByRole('button', { name: /Günü kapat/ }));
    await waitFor(() => expect(currents).toBeGreaterThan(1), T);
  });

  it('gün açarken cash_day_already_open gelirse kasa verisi yenilenir', async () => {
    loginAs(CASHIER);
    let currents = 0;
    server.use(
      http.get(`${API_URL}/api/cash/current`, () => {
        currents++;
        return HttpResponse.json({ open: null, suggestedOpeningAmount: null });
      }),
      http.post(`${API_URL}/api/cash/days/open`, () => problem(409, 'cash_day_already_open')),
    );
    mockAdvanceList([]);
    const user = userEvent.setup();
    renderApp('/kasa');
    await user.click(await screen.findByRole('button', { name: 'Gün aç' }, T));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Açılış tutarı'), '0');
    await user.click(within(dialog).getByRole('button', { name: /Günü aç/ }));
    await waitFor(() => expect(currents).toBeGreaterThan(1), T);
  });
});
