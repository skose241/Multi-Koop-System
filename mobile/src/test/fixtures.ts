import type { MilkDayDto } from '../api/generated/model';

export const summary = (over: Record<string, number | string> = {}) => ({
  carryIn: '0.00',
  milkEarnings: '5000.00',
  deductions: '1200.50',
  payouts: '0.00',
  closingBalance: '3799.50',
  ...over,
});

export const period = (
  id = 'p-now',
  start = '2026-12-01',
  end = '2026-12-31',
  status = 'Open',
) => ({
  id,
  startDate: start,
  endDate: end,
  status,
  closedAt: null,
});

export const household = { id: 'h1', memberNo: '1001', displayName: 'Test Hane' };

export const balanceOverview = (
  closing: number | string = '3799.50',
  previous: unknown[] = [],
) => ({
  household,
  currentPeriod: period(),
  current: summary({ closingBalance: closing }),
  previous,
});

export const entry = (over: Record<string, unknown> = {}) => ({
  id: 'e1',
  occurredAt: '2026-12-05T08:00:00+00:00',
  category: 'MilkEarning',
  categoryLabel: 'Süt alacağı',
  direction: 'Credit',
  amount: '250.00',
  signedAmount: '250.00',
  unit: 'Kg',
  quantity: '12.5',
  unitPrice: '20.0000',
  paymentMethod: null,
  sourceModule: 'Milk',
  description: null,
  actorUserId: null,
  actorName: 'Toplayıcı Ali',
  reversesEntryId: null,
  reversesEntryOccurredAt: null,
  isReversed: false,
  createdAt: '2026-12-05T08:00:00+00:00',
  ...over,
});

export const statement = (
  entries: unknown[],
  totalCount = entries.length,
  page = 1,
  over: Record<string, unknown> = {},
) => ({
  household,
  period: period(),
  summary: summary(),
  entries: { items: entries, page, pageSize: 20, totalCount },
  ...over,
});

export const milkDay = (over: Partial<MilkDayDto> = {}): MilkDayDto => ({
  date: '2026-12-09',
  morningKg: '12.5',
  eveningKg: null,
  totalKg: '12.5',
  morningRecordId: 'r1',
  eveningRecordId: null,
  morningCorrected: false,
  eveningCorrected: false,
  amount: null,
  ...over,
});

export const milkReport = (days: MilkDayDto[], over: Record<string, unknown> = {}) => ({
  household,
  from: '2026-12-01',
  to: '2026-12-10',
  days,
  recordCount: days.length,
  totalKg: '100',
  totalAmount: null,
  includesAmounts: false,
  ...over,
});

export const animal = (over: Record<string, unknown> = {}) => ({
  id: 'a1',
  earTag: 'TR0001',
  species: 'Cattle',
  breed: null,
  sex: 'Female',
  birthDate: '2022-03-04',
  name: 'Sarıkız',
  notes: null,
  status: 'Active',
  statusDate: null,
  owner: {
    kind: 'Household',
    householdId: 'h1',
    memberNo: '1001',
    name: 'Test Hane',
    customerId: null,
  },
  turkvetStatus: 'NotSynced',
  turkvetSyncedAt: null,
  createdAt: '2026-01-01T00:00:00Z',
  ...over,
});

export const vetRecord = (over: Record<string, unknown> = {}) => ({
  id: 'v1',
  performedAt: '2026-12-02T09:00:00+00:00',
  veterinarianName: 'Vet Ayşe',
  description: 'Aşı yapıldı',
  lines: [
    {
      kind: 'Service',
      name: 'Muayene',
      unit: 'Service',
      quantity: 1,
      unitPrice: '100.00',
      amount: '100.00',
    },
    {
      kind: 'Medicine',
      name: 'Şap aşısı',
      unit: 'Dose',
      quantity: 2,
      unitPrice: '50.00',
      amount: '100.00',
    },
  ],
  animals: [{ id: 'a1', earTag: 'TR0001' }],
  total: '200.00',
  paidAmount: '50.00',
  outstanding: '150.00',
  paymentStatus: 'Partial',
  nextCheckDate: '2026-12-20',
  nextCheckKind: 'Vaccination',
  ...over,
});

export const check = (over: Record<string, unknown> = {}) => ({
  recordId: 'v1',
  checkDate: '2026-12-20',
  checkKind: 'Vaccination',
  animals: [{ id: 'a1', earTag: 'TR0001' }],
  veterinarianName: 'Vet Ayşe',
  ...over,
});

export const notification = (over: Record<string, unknown> = {}) => ({
  id: 'n1',
  type: 'milk.recorded',
  title: 'Süt kaydı girildi',
  body: 'Sabah sütünüz kaydedildi.',
  createdAt: '2026-12-10T05:00:00+00:00',
  isRead: false,
  ...over,
});

export const notifications = (items: unknown[], unread = items.length, total = items.length) => ({
  items,
  page: 1,
  pageSize: 20,
  totalCount: total,
  unreadCount: unread,
});

export const priceItem = (over: Record<string, unknown> = {}) => ({
  id: 'p1',
  code: 'MILK',
  name: 'Süt',
  unit: 'Kg',
  module: 'Milk',
  currentPrice: '20.5',
  currentValidFrom: '2026-11-01T00:00:00+03:00',
  nextPrice: null,
  nextValidFrom: null,
  ...over,
});

export const advance = (over: Record<string, unknown> = {}) => ({
  id: 'ad1',
  householdId: 'h1',
  memberNo: '1001',
  householdName: 'Test Hane',
  amount: '1250.00',
  note: null,
  status: 'Requested',
  requestedByName: 'Test Çiftçi',
  requestedAt: '2026-12-10T06:00:00+00:00',
  requestedOnBehalf: false,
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
  canCancel: true,
  canReverse: false,
  reversedByName: null,
  reversedAt: null,
  reverseReason: null,
  ...over,
});

export const paged = (items: unknown[], totalCount = items.length, page = 1) => ({
  items,
  page,
  pageSize: 20,
  totalCount,
});

export const creditSale = (over: Record<string, unknown> = {}) => ({
  id: 's1',
  clientId: 'c1',
  householdId: 'h2',
  memberNo: '2002',
  householdName: 'Komşu Hane',
  amount: '320.50',
  receiptNo: 'F-1',
  description: null,
  saleDate: '2026-12-10',
  createdByUserId: 'u1',
  createdByName: 'Test Çiftçi',
  createdAt: '2026-12-10T07:00:00+00:00',
  isCancelled: false,
  cancelledAt: null,
  cancelledByName: null,
  cancelReason: null,
  ledgerEntryId: 'l1',
  canCancel: true,
  ...over,
});

export const creditSaleList = (sales: unknown[]) => ({
  page: paged(sales),
  activeCount: sales.length,
  activeTotal: '0.00',
});

export const cashDay = (over: Record<string, unknown> = {}) => ({
  id: 'cd1',
  businessDate: '2026-12-10',
  status: 'Open',
  openingAmount: '1000.00',
  openingNote: null,
  openedByName: 'Kasiyer',
  openedAt: '2026-12-10T05:00:00+00:00',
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
});

export const cashCurrent = (day: Record<string, unknown> | null = cashDay()) => ({
  open: day ? { day, movements: [] } : null,
  suggestedOpeningAmount: '1000.00',
});
