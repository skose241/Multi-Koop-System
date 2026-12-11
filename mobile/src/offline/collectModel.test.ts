import { makePackage, newRow, USER_A } from '../test/offlineHarness';
import {
  buildCollectView,
  cellOf,
  homeSummary,
  isUnusualKg,
  nextEmptyHousehold,
} from './collectModel';
import type { PkgRecord, QueueRow } from './types';

const rec = (over: Partial<PkgRecord> = {}): PkgRecord => ({
  id: 's1',
  clientId: null,
  householdId: 'h1',
  memberNo: '1001',
  displayName: 'Ali Yılmaz',
  collectionDate: '2026-12-10',
  session: 'Morning',
  kg: '10',
  recordedByMe: true,
  isOffRoute: false,
  isCorrected: false,
  canCorrect: true,
  ...over,
});

const queued = (
  over: Partial<ReturnType<typeof newRow>> = {},
  extra: Partial<QueueRow> = {},
): QueueRow => ({
  ...newRow(over),
  status: 'pending',
  problemKind: null,
  attempts: 0,
  sendStarted: false,
  maybeWritten: false,
  lastErrorCode: null,
  lastErrorMessage: null,
  existingRecordId: null,
  existingKg: null,
  existingRecordedByMe: null,
  ...extra,
});

const base = { date: '2026-12-10', session: 'Morning' as const, routeId: 'r1' };

describe('toplama listesi modeli', () => {
  it('güzergah sırası korunur; durumlar yazıyla ayrışır; kalan hane ve toplam doğru (gram toplamı)', () => {
    const pkg = makePackage({
      records: [
        rec({ householdId: 'h1', kg: '10.1' }),
        rec({
          id: 's2',
          householdId: 'h3',
          memberNo: '1003',
          displayName: 'Çiğdem Öztürk',
          kg: '99',
          recordedByMe: false,
        }),
      ],
    });
    const queue = [queued({ householdId: 'h2', memberNo: '1002', kg: '0.2' })];
    const v = buildCollectView({ pkg, queue, ...base });
    expect(v.rows.map((r) => [r.household.id, r.status])).toEqual([
      ['h1', 'sent'],
      ['h2', 'queued'],
      ['h3', 'other'], // başka toplayıcının girdiği sağım dolu görünür
    ]);
    expect(v.remaining).toBe(0);
    expect(v.totalGrams).toBe(10300); // 10,1 + 0,2 (başkasının 99'u toplamda yok)
  });

  it('sorunlu kayıt "problem" görünür ve toplama katılmaz', () => {
    const pkg = makePackage();
    const q = queued({ householdId: 'h2' }, { status: 'problem', problemKind: 'conflict' });
    const v = buildCollectView({ pkg, queue: [q], ...base });
    expect(v.rows.find((r) => r.household.id === 'h2')?.status).toBe('problem');
    expect(v.totalGrams).toBe(0);
    expect(v.remaining).toBe(2);
  });

  it('arama tüm aktif hanelerde, güzergah dışı haneler etiketli; Türkçe harf duyarsız', () => {
    const pkg = makePackage();
    const v = buildCollectView({ pkg, queue: [], ...base, query: 'ibrahim' });
    expect(v.rows.map((r) => [r.household.id, r.offRoute])).toEqual([['h4', true]]);
    expect(
      buildCollectView({ pkg, queue: [], ...base, query: 'ISIK' }).rows.map((r) => r.household.id),
    ).toEqual(['h2']);
    expect(buildCollectView({ pkg, queue: [], ...base, query: '100' }).rows).toHaveLength(4);
  });

  it('güzergah dışına girilen kayıt listede kalır ve toplama katılır', () => {
    const pkg = makePackage();
    const q = queued({ householdId: 'h4', memberNo: '1004', displayName: 'İbrahim Gül', kg: '5' });
    const v = buildCollectView({ pkg, queue: [q], ...base });
    expect(v.rows.at(-1)).toMatchObject({ offRoute: true, status: 'queued' });
    expect(v.totalGrams).toBe(5000);
    expect(v.remaining).toBe(3);
  });

  it('güzergahı olmayan kullanıcıda etiket ve kalan hane yok', () => {
    const pkg = makePackage({ routes: [] });
    const v = buildCollectView({ pkg, queue: [], ...base, routeId: null, query: 'ali' });
    expect(v.hasRoutes).toBe(false);
    expect(v.rows[0]?.offRoute).toBe(false);
    expect(v.remaining).toBe(0);
  });

  it('farklı gün/sağımın kaydı bu hücreyi doldurmaz', () => {
    const pkg = makePackage({
      records: [rec({ collectionDate: '2026-12-09' }), rec({ id: 's3', session: 'Evening' })],
    });
    expect(cellOf(pkg, [], 'h1', '2026-12-10', 'Morning').status).toBe('empty');
    expect(cellOf(pkg, [], 'h1', '2026-12-09', 'Morning').status).toBe('sent');
    expect(cellOf(pkg, [], 'h1', '2026-12-10', 'Evening').status).toBe('sent');
  });

  it('"sıradaki hane": güzergahta girilmemiş sonraki haneyi bulur, atlar, bitince null', () => {
    const pkg = makePackage({ records: [rec({ householdId: 'h2', memberNo: '1002' })] });
    const args = { pkg, queue: [] as QueueRow[], ...base };
    expect(nextEmptyHousehold({ ...args, currentId: 'h1' })?.id).toBe('h3'); // h2 dolu, atlandı
    expect(nextEmptyHousehold({ ...args, currentId: 'h3' })).toBeNull();
    expect(nextEmptyHousehold({ ...args, currentId: 'h4' })?.id).toBe('h1'); // güzergah dışı haneden başa
  });

  it('alışılmadık yüksek değer: kayıt yoksa 200 kg üstü; varsa en büyük son kaydın 2 katından fazla', () => {
    const none = makePackage();
    expect(isUnusualKg(200_000, 'h1', none)).toBe(false);
    expect(isUnusualKg(200_001, 'h1', none)).toBe(true);
    const some = makePackage({
      records: [rec({ kg: '20' }), rec({ id: 's2', collectionDate: '2026-12-09', kg: '30' })],
    });
    expect(isUnusualKg(60_000, 'h1', some)).toBe(false);
    expect(isUnusualKg(60_001, 'h1', some)).toBe(true);
    expect(isUnusualKg(250_000, 'h2', some)).toBe(true); // başka hanenin geçmişi sayılmaz
    expect(isUnusualKg(250_000, 'h1', null)).toBe(true);
  });

  it('ana sayfa özeti: girilen / toplam hane, bekleyen ve sorunlu', () => {
    const pkg = makePackage({ records: [rec({ householdId: 'h1' })] });
    const queue = [
      queued({ householdId: 'h2' }),
      queued({ householdId: 'h3', userId: USER_A }, { status: 'problem', problemKind: 'unknown' }),
    ];
    expect(homeSummary(pkg, queue, '2026-12-10', 'Morning')).toEqual({
      total: 3,
      entered: 3,
      pending: 1,
      problems: 1,
    });
    expect(homeSummary(null, queue, '2026-12-10', 'Morning')).toEqual({
      total: 0,
      entered: 0,
      pending: 1,
      problems: 1,
    });
  });
});
