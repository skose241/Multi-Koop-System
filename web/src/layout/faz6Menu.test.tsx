import { screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../test/renderApp';
import { API_URL, server } from '../test/server';
import { loginAs } from '../test/session';
import { P } from '../auth/permissions';

const T = { timeout: 10000 };
const LINKS = ['Veresiye satış', 'Avans talepleri', 'Kasa', 'Kasa raporları'];

beforeEach(() =>
  server.use(
    http.get(`${API_URL}/api/health`, () =>
      HttpResponse.json({ status: 'ok', version: '1', database: 'ok' }),
    ),
  ),
);

async function visible(permissions: string[]) {
  loginAs(permissions);
  renderApp('/');
  await screen.findByRole('link', { name: 'Sistem Durumu' }, T);
  return LINKS.filter((l) => screen.queryByRole('link', { name: l }) !== null);
}

describe('Faz 6 menüsü izne göre', () => {
  it('kasiyer: veresiye, avans, kasa ve raporlar', async () => {
    expect(
      await visible([
        P.CreditSaleCreate,
        P.AdvanceRequest,
        P.AdvancePayout,
        P.CashDayManage,
        P.CashMovementCreate,
        P.CashReportView,
      ]),
    ).toEqual(LINKS);
  });

  it('muhasebe: veresiye listesi ve avans (cari hesap izniyle), kasa raporu yok', async () => {
    expect(await visible([P.LedgerView, P.LedgerEntryReverse, P.AdvanceApprove])).toEqual([
      'Veresiye satış',
      'Avans talepleri',
    ]);
  });

  it('yönetim kurulu: avans onayı ve kasa raporu; kasa ekranı yok', async () => {
    expect(await visible([P.AdvanceApprove, P.CashReportView])).toEqual([
      'Avans talepleri',
      'Kasa raporları',
    ]);
  });

  it('yalnızca eski tarihli veresiye izni olan veresiye menüsünü görür', async () => {
    expect(await visible([P.CreditSaleCreateAnyDate])).toEqual(['Veresiye satış']);
  });

  it('izinsiz kullanıcı hiçbirini görmez', async () => {
    expect(await visible([P.HouseholdsViewBasic])).toEqual([]);
  });
});
