import { http, HttpResponse } from 'msw';
import { API_URL, server } from '../../test/server';

export const T = { timeout: 10000 };
export const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

export const SUCU = ['Water.Request', 'Water.Approve', 'Households.View.Basic'];
export const MAKINE = ['Machine.Request', 'Machine.Approve', 'Households.View.Basic'];
export const YONETIM = ['Reservations.Rules.Manage'];

export function resource(over: Record<string, unknown> = {}) {
  return {
    id: 'r-well-1',
    kind: 'Well',
    name: 'Merkez Kuyu',
    isActive: true,
    poolId: 'pool-1',
    poolName: 'Aşağı Havuz',
    poolWaterStatus: 'Sufficient',
    maxHours: '4',
    minGapHours: 240,
    currentHourlyPrice: '30.00',
    note: null,
    ...over,
  };
}

export const MACHINE = resource({
  id: 'r-mac-1',
  kind: 'Machine',
  name: 'Traktör 1',
  poolId: null,
  poolName: null,
  poolWaterStatus: null,
  maxHours: null,
  minGapHours: null,
  currentHourlyPrice: '250.00',
});

export function reservation(over: Record<string, unknown> = {}) {
  return {
    id: 'rez-1',
    clientId: null,
    kind: 'Well',
    resourceId: 'r-well-1',
    resourceName: 'Merkez Kuyu',
    poolId: 'pool-1',
    poolName: 'Aşağı Havuz',
    householdId: 'h-1',
    memberNo: '1001',
    householdName: 'Yılmaz Hanesi',
    startAt: '2026-12-20T11:00:00Z',
    endAt: '2026-12-20T13:00:00Z',
    hours: '2.0',
    status: 'Pending',
    isExpiredNow: false,
    requestedStartAt: '2026-12-20T11:00:00Z',
    requestedEndAt: '2026-12-20T13:00:00Z',
    timeChanged: false,
    requestedResourceName: null,
    note: null,
    requestedByName: 'Sucu Ali',
    requestedAt: '2026-12-17T08:00:00Z',
    requestedOnBehalf: true,
    decidedByName: null,
    decidedAt: null,
    decisionNote: null,
    selfApproved: null,
    operatorUserId: null,
    operatorName: null,
    exceededLimit: null,
    exceedReason: null,
    exceededByName: null,
    exceededForSelf: null,
    exceededMaxDuration: null,
    exceededMinGap: null,
    exceededOpenLimit: null,
    expiredAt: null,
    cancelledByName: null,
    cancelledAt: null,
    cancelReason: null,
    actualStartAt: null,
    actualHours: null,
    unitPrice: null,
    chargeAmount: null,
    completedByName: null,
    completedAt: null,
    correctionCount: 0,
    lateEntered: false,
    notUsedByName: null,
    notUsedAt: null,
    notUsedReason: null,
    canCancel: false,
    canApprove: false,
    canComplete: false,
    canMarkNotUsed: false,
    canCorrect: false,
    canChangeOperator: false,
    ...over,
  };
}

export const paged = (items: unknown[]) => ({
  items,
  page: 1,
  pageSize: 20,
  totalCount: items.length,
});

/** Kaynak ve havuz listeleri (her rezervasyon ekranının ortak çağrıları). */
export function mockBase(resources: unknown[] = [resource(), MACHINE], pools: unknown[] = []) {
  server.use(
    http.get(`${API_URL}/api/reservations/resources`, () => HttpResponse.json(resources)),
    http.get(`${API_URL}/api/reservations/pools`, () => HttpResponse.json(pools)),
  );
}

export function mockList(items: unknown[], onUrl?: (u: URL) => void) {
  server.use(
    http.get(`${API_URL}/api/reservations/requests`, ({ request }) => {
      onUrl?.(new URL(request.url));
      return HttpResponse.json(paged(items));
    }),
  );
}

export function mockHouseholds() {
  server.use(
    http.get(`${API_URL}/api/households`, () =>
      HttpResponse.json({
        items: [{ id: 'h-1', memberNo: '1001', displayName: 'Yılmaz Hanesi', status: 'Active' }],
        page: 1,
        pageSize: 20,
        totalCount: 1,
      }),
    ),
  );
}
