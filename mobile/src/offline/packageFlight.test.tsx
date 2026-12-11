import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, render, waitFor } from '@testing-library/react-native';
import { useEffect } from 'react';
import { AuthProvider, useAuth, type AuthContextValue } from '../auth/AuthContext';
import type { AuthTokensDto } from '../api/generated/model';
import { deferred } from '../test/authHarness';
import { COLLECTOR_PERMS, packageDto } from '../test/collectFixtures';
import { json, mockFetch, problem, tokens } from '../test/fetchMock';
import { batchCreated } from '../test/collectFixtures';
import { newRow } from '../test/offlineHarness';
import { OfflineProvider, useOffline, type OfflineValue } from './OfflineContext';
import { getOfflineStore } from './store';

const holder: { auth: AuthContextValue | null; offline: OfflineValue | null } = {
  auth: null,
  offline: null,
};
function Probe() {
  const a = useAuth();
  const o = useOffline();
  useEffect(() => {
    holder.auth = a;
    holder.offline = o;
  });
  return null;
}

const T = (n: string) => tokens(n) as AuthTokensDto;
const meOf = (userId: string) =>
  json(200, { userId, fullName: userId, householdId: null, permissions: COLLECTOR_PERMS });

async function setup(routes: Parameters<typeof mockFetch>[0]) {
  const api = mockFetch({
    'POST /api/auth/refresh': () => problem(401, 'unauthorized'),
    'GET /api/notifications': () =>
      json(200, { items: [], page: 1, pageSize: 20, totalCount: 0, unreadCount: 0 }),
    ...routes,
  });
  await render(
    <QueryClientProvider client={new QueryClient()}>
      <AuthProvider>
        <OfflineProvider>
          <Probe />
        </OfflineProvider>
      </AuthProvider>
    </QueryClientProvider>,
  );
  await act(async () => {});
  return api;
}

describe('paket indirme: kullanıcıya bağlı', () => {
  it('önceki kullanıcının uçuştaki indirmesi yeni kullanıcıya verilmez; eski yanıt yazılmaz', async () => {
    let current = 'u1';
    const gate = deferred<Response>();
    let packageCalls = 0;
    const api = await setup({
      'GET /api/me': () => meOf(current),
      'GET /api/milk/collector-package': () => {
        packageCalls += 1;
        return packageCalls === 1 ? (gate.promise as unknown as Response) : json(200, packageDto());
      },
    });
    const repo = await getOfflineStore();
    await act(async () => holder.auth!.signIn(T('1')));
    await waitFor(() => expect(api.count('GET /api/milk/collector-package')).toBe(1));
    // Başka kullanıcı giriyor; u1'in indirmesi hâlâ sürüyor.
    current = 'u2';
    await act(async () => holder.auth!.signIn(T('2')));
    await waitFor(async () => expect(await repo.getPackage('u2')).not.toBeNull());
    expect(api.count('GET /api/milk/collector-package')).toBe(2);
    // Eski yanıt şimdi gelir: u1 için yazılmaz.
    await act(async () => {
      gate.resolve(json(200, packageDto()));
    });
    expect(await repo.getPackage('u1')).toBeNull();
  });

  it('çıkıştan sonra gelen indirme yanıtı yazılmaz', async () => {
    const gate = deferred<Response>();
    const api = await setup({
      'GET /api/me': () => meOf('u1'),
      'GET /api/milk/collector-package': () => gate.promise as unknown as Response,
      'POST /api/auth/logout': () => new Response(null, { status: 204 }),
    });
    const repo = await getOfflineStore();
    await act(async () => holder.auth!.signIn(T('1')));
    await waitFor(() => expect(api.count('GET /api/milk/collector-package')).toBe(1));
    await act(async () => {
      await holder.auth!.signOut({ force: true });
    });
    await act(async () => {
      gate.resolve(json(200, packageDto()));
    });
    expect(await repo.getPackage('u1')).toBeNull();
  });

  it('eşitleme turu sürerken inen paket, tur bitince (kayıt gönderildiyse) yeniden indirilir', async () => {
    const gate = deferred<Response>();
    const api = await setup({
      'GET /api/me': () => meOf('u1'),
      'GET /api/milk/collector-package': () => json(200, packageDto()),
      'POST /api/milk/records/batch': (req) => {
        void req;
        return gate.promise as unknown as Response;
      },
    });
    const repo = await getOfflineStore();
    await act(async () => holder.auth!.signIn(T('1')));
    await waitFor(async () => expect(await repo.getPackage('u1')).not.toBeNull());
    await waitFor(() => expect(holder.offline!.syncing).toBe(false));
    const before = api.count('GET /api/milk/collector-package');
    const row = newRow({ userId: 'u1' });
    await repo.insertQueue(row);
    let round!: Promise<unknown>;
    await act(async () => {
      round = holder.offline!.syncNow();
    });
    await waitFor(() => expect(api.count('POST /api/milk/records/batch')).toBe(1));
    // Tur sürerken paket iner (kayıt henüz gönderilmedi).
    await act(async () => {
      await holder.offline!.refreshPackage(true);
    });
    expect(api.count('GET /api/milk/collector-package')).toBe(before + 1);
    await act(async () => {
      gate.resolve(json(200, batchCreated([{ ...row, kg: Number(row.kg) }] as never)));
      await round;
    });
    await waitFor(() => expect(api.count('GET /api/milk/collector-package')).toBe(before + 2));
    expect(await repo.listQueue('u1')).toEqual([]);
  });
});
