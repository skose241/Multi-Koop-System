import { http, HttpResponse } from 'msw';
import { API_URL, server } from '../../test/server';

export const T = { timeout: 10000 };
export const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

export const VET_PERMS = [
  'Vet.Animals.Manage',
  'Vet.Records.View',
  'Vet.Records.Manage',
  'Vet.Records.MarkPaid',
  'Vet.Prices.Manage',
  'Vet.Customers.Manage',
  'Vet.Reports.View',
  'Households.View.Basic',
];
export const FARMER_PERMS = ['Vet.Animals.View.Own', 'Vet.Records.View.Own'];

export const household = {
  id: 'h-1',
  memberNo: '1001',
  displayName: 'Yılmaz Hanesi',
  status: 'Active',
};

export const party = {
  kind: 'Household',
  householdId: 'h-1',
  customerId: null,
  memberNo: '1001',
  name: 'Yılmaz Hanesi',
  phone: null,
  phoneIsMasked: false,
  isActive: true,
};

export const priceItems = [
  {
    id: 'pi-1',
    name: 'Muayene',
    kind: 'Service',
    unit: 'Service',
    isActive: true,
    currentPrice: '150.0000',
    priceValidFrom: '2026-01-01T00:00:00Z',
    createdAt: '2026-01-01T00:00:00Z',
  },
  {
    id: 'pi-2',
    name: 'Antibiyotik',
    kind: 'Medicine',
    unit: 'Package',
    isActive: true,
    currentPrice: '80.5000',
    priceValidFrom: '2026-01-01T00:00:00Z',
    createdAt: '2026-01-01T00:00:00Z',
  },
];

export function summary(over: Record<string, unknown> = {}) {
  return {
    id: 'r-1',
    performedAt: '2026-12-01T09:00:00Z',
    customer: party,
    description: 'Aşı yapıldı',
    serviceTotal: '300.00',
    medicineTotal: '0.00',
    total: '300.00',
    paidAmount: '0.00',
    outstanding: '300.00',
    paymentStatus: 'Unpaid',
    status: 'Active',
    nextCheckDate: null,
    nextCheckKind: null,
    animalTags: [],
    revision: 0,
    ...over,
  };
}

export function detail(over: Record<string, unknown> = {}, sum: Record<string, unknown> = {}) {
  return {
    summary: summary(sum),
    internalNote: 'Sahibi geç ödeyebilir',
    lines: [
      {
        id: 'l-1',
        kind: 'Service',
        priceItemId: 'pi-1',
        name: 'Muayene',
        unit: 'Service',
        quantity: '2.000',
        unitPrice: '150.0000',
        amount: '300.00',
      },
    ],
    animals: [],
    revisions: [],
    payments: [],
    cancelledAt: null,
    cancelReason: null,
    ...over,
  };
}

export const paged = <T>(items: T[]) => ({
  items,
  page: 1,
  pageSize: 20,
  totalCount: items.length,
});

export function mockHouseholds() {
  server.use(http.get(`${API_URL}/api/households`, () => HttpResponse.json(paged([household]))));
}

export function mockPriceItems() {
  server.use(http.get(`${API_URL}/api/vet/price-items`, () => HttpResponse.json(priceItems)));
}

export function mockAnimals(items: unknown[] = []) {
  server.use(http.get(`${API_URL}/api/vet/animals`, () => HttpResponse.json(paged(items))));
}
