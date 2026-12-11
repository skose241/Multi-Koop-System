import { HOUSEHOLDS } from './offlineHarness';

export const COLLECTOR_PERMS = ['Milk.Record.Create', 'Milk.Record.CorrectOwn'];

export const packageDto = (over: Record<string, unknown> = {}) => ({
  serverTime: '2026-12-10T09:00:00+00:00',
  today: '2026-12-10',
  maxBackdateDays: 2,
  maxKgPerSession: 2000,
  maxBatchSize: 200,
  routes: [{ id: 'r1', name: 'Merkez', householdIds: ['h1', 'h2', 'h3'] }],
  households: HOUSEHOLDS,
  records: [],
  ...over,
});

export const pkgRecord = (over: Record<string, unknown> = {}) => ({
  id: 'srv-1',
  clientId: null,
  householdId: 'h1',
  memberNo: '1001',
  displayName: 'Ali Yılmaz',
  collectionDate: '2026-12-10',
  session: 'Morning',
  kg: 10,
  recordedByMe: false,
  isOffRoute: false,
  isCorrected: false,
  canCorrect: false,
  ...over,
});

interface BatchItem {
  clientId: string;
  householdId: string;
  collectionDate: string;
  session: string;
  kg: number;
}

export const recordDto = (i: BatchItem) => ({
  id: `srv-${i.clientId.slice(0, 6)}`,
  clientId: i.clientId,
  householdId: i.householdId,
  memberNo: HOUSEHOLDS.find((h) => h.id === i.householdId)?.memberNo ?? '',
  householdName: HOUSEHOLDS.find((h) => h.id === i.householdId)?.displayName ?? '',
  collectionDate: i.collectionDate,
  session: i.session,
  readKg: i.kg,
  correctedKg: null,
  kg: i.kg,
  revision: 0,
  source: 'Manual',
  isOffRoute: false,
  collectorName: null,
  measuredAt: '2026-12-10T09:00:00Z',
  createdAt: '2026-12-10T09:00:00Z',
  lastCorrectedAt: null,
});

export const batchCreated = (items: BatchItem[]) => ({
  results: items.map((i) => ({
    clientId: i.clientId,
    outcome: 'Created',
    record: recordDto(i),
    errorCode: null,
    message: null,
    existingRecord: null,
  })),
  created: items.length,
  alreadyExisted: 0,
  conflicts: 0,
  errors: 0,
});
