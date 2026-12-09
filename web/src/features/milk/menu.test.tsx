import { screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { renderApp } from '../../test/renderApp';
import { API_URL, server } from '../../test/server';
import { loginAs } from '../../test/session';

const T = { timeout: 10000 };
const MILK_LINKS = [
  'Günlük liste',
  'Bugünkü listem',
  'Süt kaydı gir',
  'Güzergahlar',
  'Mutabakat',
  'Sütüm',
];

beforeEach(() =>
  server.use(
    http.get(`${API_URL}/api/health`, () =>
      HttpResponse.json({ status: 'ok', version: '1', database: 'ok' }),
    ),
  ),
);

async function visibleMilkLinks(permissions: string[]) {
  loginAs(permissions);
  renderApp('/');
  await screen.findByRole('link', { name: 'Sistem Durumu' }, T);
  return MILK_LINKS.filter((l) => screen.queryByRole('link', { name: l }) !== null);
}

describe('Süt menüsü izne göre', () => {
  it('toplayıcı: günlük liste, bugünkü listem, kayıt gir, Sütüm', async () => {
    const links = await visibleMilkLinks([
      'Milk.Record.Create',
      'Milk.Record.View',
      'Milk.Record.CorrectOwn',
      'Milk.Record.View.Own',
      'Households.View.Basic',
    ]);
    expect(links).toEqual(['Günlük liste', 'Bugünkü listem', 'Süt kaydı gir', 'Sütüm']);
    expect(screen.getByText('Süt')).toBeInTheDocument();
  });

  it('muhasebe: bugünkü listem hariç hepsi', async () => {
    const links = await visibleMilkLinks([
      'Milk.Record.View',
      'Milk.Record.View.Own',
      'Milk.Record.CorrectAny',
      'Milk.Routes.Manage',
      'Reports.View',
      'Ledger.View',
    ]);
    expect(links).toEqual(['Günlük liste', 'Süt kaydı gir', 'Güzergahlar', 'Mutabakat', 'Sütüm']);
  });

  it('yönetim kurulu: günlük liste, mutabakat, Sütüm', async () => {
    const links = await visibleMilkLinks([
      'Milk.Record.View',
      'Milk.Record.View.Own',
      'Reports.View',
      'Ledger.View',
    ]);
    expect(links).toEqual(['Günlük liste', 'Mutabakat', 'Sütüm']);
  });

  it('çiftçi: yalnızca Sütüm', async () => {
    const links = await visibleMilkLinks(['Milk.Record.View.Own', 'Households.View.Own']);
    expect(links).toEqual(['Sütüm']);
  });

  it('sistem sahibi süt ekranlarını görmez', async () => {
    const links = await visibleMilkLinks(['Users.Manage', 'Roles.Manage', 'Audit.View.Technical']);
    expect(links).toEqual([]);
    expect(screen.queryByText('Süt')).not.toBeInTheDocument();
  });
});
