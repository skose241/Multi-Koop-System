import { http, HttpResponse } from 'msw';
import { API_URL, server } from '../../test/server';

export const T = { timeout: 10000 };
export const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
export const delay = (ms = 300) => new Promise((r) => setTimeout(r, ms));

export const CASHIER = [
  'Credit.Sale.Create',
  'Advance.Request',
  'Advance.Payout',
  'Cash.Day.Manage',
  'Cash.Movement.Create',
  'Cash.Report.View',
  'Households.View.Basic',
];
export const APPROVER = ['Advance.Approve', 'Households.View.Basic'];
export const ACCOUNTANT = ['Ledger.View', 'Ledger.Entry.Reverse', 'Advance.Approve'];

export function advance(over: Record<string, unknown> = {}) {
  return {
    id: 'a-1',
    householdId: 'h-1',
    memberNo: '1001',
    householdName: 'Yılmaz Hanesi',
    amount: '2500.00',
    note: null,
    status: 'Requested',
    requestedByName: 'Muhasebe Personeli',
    requestedAt: '2026-12-12T08:00:00Z',
    requestedOnBehalf: true,
    decidedByName: null,
    decidedAt: null,
    decisionNote: null,
    selfApproved: null,
    expiresAt: null,
    isExpiredNow: false,
    expiredAt: null,
    cancelledByName: null,
    cancelledAt: null,
    cancelReason: null,
    paidByName: null,
    paidAt: null,
    canPay: false,
    canCancel: false,
    canReverse: false,
    reversedByName: null,
    reversedAt: null,
    reverseReason: null,
    ...over,
  };
}

/** 12 Aralık'ta onay, 7 gün: son ödeme günü 19.12.2026 (süre 20.12.2026 00:00 Türkiye = 19.12 21:00 UTC). */
export const APPROVED = {
  status: 'Approved',
  decidedByName: 'Yönetim Kurulu',
  decidedAt: '2026-12-12T09:00:00Z',
  expiresAt: '2026-12-19T21:00:00Z',
};

export function paged<T>(items: T[]) {
  return { items, page: 1, pageSize: 20, totalCount: items.length };
}

export function cashDay(over: Record<string, unknown> = {}) {
  return {
    id: 'd-1',
    businessDate: '2026-12-12',
    status: 'Open',
    openingAmount: '1000.00',
    openingNote: null,
    openedByName: 'Kasiyer',
    openedAt: '2026-12-12T05:00:00Z',
    advancePayoutsTotal: '0.00',
    advanceReversalsTotal: '0.00',
    manualInTotal: '0.00',
    manualOutTotal: '0.00',
    movementCount: 0,
    expectedAmount: '1000.00',
    countedAmount: null,
    difference: null,
    closingNote: null,
    closedByName: null,
    closedAt: null,
    previousClosingAmount: null,
    openingDifference: null,
    ...over,
  };
}

export function movement(over: Record<string, unknown> = {}) {
  return {
    id: 'm-1',
    type: 'ManualIn',
    direction: 'In',
    amount: '100.00',
    description: 'Bozuk para',
    advanceRequestId: null,
    advanceMemberNo: null,
    advanceHouseholdName: null,
    createdByName: 'Kasiyer',
    createdAt: '2026-12-12T06:00:00Z',
    ...over,
  };
}

export function mockCurrent(open: unknown, suggested: string | null = null) {
  server.use(
    http.get(`${API_URL}/api/cash/current`, () =>
      HttpResponse.json({ open, suggestedOpeningAmount: suggested }),
    ),
  );
}

export function mockAdvanceList(items: unknown[], onUrl?: (u: URL) => void) {
  server.use(
    http.get(`${API_URL}/api/advance/requests`, ({ request }) => {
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
