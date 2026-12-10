import { screen } from '@testing-library/react-native';
import * as qc from '../../queryClient';
import { json } from '../../test/fetchMock';
import { freezeDate, renderFarmerApp } from '../../test/farmerApp';
import { balanceOverview } from '../../test/fixtures';
import { press } from '../../test/renderApp';
import { secureStoreData } from '../../test/secureStoreMock';

beforeEach(() => freezeDate('2026-12-10T09:00:00Z'));
afterEach(() => jest.useRealTimers());

describe('Oturum ve önbellek', () => {
  const spy = () => jest.spyOn(qc, 'createQueryClient');
  afterEach(() => jest.restoreAllMocks());

  it('çıkıştan sonra önbellekte veri kalmaz ve ekranda önceki kullanıcının verisi görünmez', async () => {
    const created = spy();
    await renderFarmerApp({
      'GET /api/ledger/households/h1/balance': () => json(200, balanceOverview()),
      'POST /api/auth/logout': () => new Response(null, { status: 204 }),
    });
    expect(await screen.findByText('3.799,50 ₺')).toBeTruthy();
    expect(created.mock.results[0]!.value.getQueryCache().getAll().length).toBeGreaterThan(0);

    await press('Ayarlar');
    await press('Çıkış yap');
    await press('Evet, çıkış yap');
    expect(await screen.findByLabelText('Giriş yap')).toBeTruthy();
    expect(screen.queryByText('3.799,50 ₺')).toBeNull();
    expect(created.mock.results[0]!.value.getQueryCache().getAll().length).toBe(0);
  });

  it('veri diske yazılmaz: yalnızca belirteçler SecureStore’da durur', async () => {
    await renderFarmerApp({
      'GET /api/ledger/households/h1/balance': () => json(200, balanceOverview()),
    });
    await screen.findByText('3.799,50 ₺');
    expect([...secureStoreData.keys()].sort()).toEqual(['mk_refresh_token']);
    expect([...secureStoreData.values()].join(' ')).not.toContain('3799');
  });
});
