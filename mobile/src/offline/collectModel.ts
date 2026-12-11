import { UNUSUAL_KG_FACTOR, UNUSUAL_KG_WITHOUT_HISTORY } from './limits';
import { sumGrams, toGrams } from './kg';
import { matchesQuery } from './search';
import type { PackageData, PkgHousehold, PkgRecord, QueueRow, Session } from './types';

/**
 * Hücre durumu (ekranda YAZIYLA gösterilir): empty = Girilmedi, queued = Telefonda, gönderilecek,
 * sent = Gönderildi, problem = Sorunlu, other = başka toplayıcı girdi.
 */
export type CellStatus = 'empty' | 'queued' | 'sent' | 'problem' | 'other';

export interface CellState {
  status: CellStatus;
  kg: string | null;
  queue: QueueRow | null;
  record: PkgRecord | null;
}

export function cellOf(
  pkg: PackageData | null,
  queue: QueueRow[],
  householdId: string,
  date: string,
  session: Session,
): CellState {
  const q =
    queue.find(
      (r) => r.householdId === householdId && r.collectionDate === date && r.session === session,
    ) ?? null;
  const rec =
    pkg?.records.find(
      (r) => r.householdId === householdId && r.collectionDate === date && r.session === session,
    ) ?? null;
  if (q) {
    return {
      status: q.status === 'problem' ? 'problem' : 'queued',
      kg: q.kg,
      queue: q,
      record: rec,
    };
  }
  if (rec) {
    return { status: rec.recordedByMe ? 'sent' : 'other', kg: rec.kg, queue: null, record: rec };
  }
  return { status: 'empty', kg: null, queue: null, record: null };
}

export interface CollectRow extends CellState {
  household: PkgHousehold;
  offRoute: boolean;
}

export interface CollectView {
  rows: CollectRow[];
  /** Seçili güzergahta henüz girilmemiş hane sayısı. */
  remaining: number;
  routeTotal: number;
  /** Sizin girdiğiniz (telefonda + gönderilmiş) toplam, gram. */
  totalGrams: number;
  hasRoutes: boolean;
}

export function myRouteHouseholdIds(pkg: PackageData): Set<string> {
  return new Set(pkg.routes.flatMap((r) => r.householdIds));
}

export function buildCollectView(input: {
  pkg: PackageData;
  queue: QueueRow[];
  routeId: string | null;
  date: string;
  session: Session;
  query?: string;
}): CollectView {
  const { pkg, queue, date, session } = input;
  const byId = new Map(pkg.households.map((h) => [h.id, h]));
  const route = pkg.routes.find((r) => r.id === input.routeId) ?? pkg.routes[0] ?? null;
  const mine = myRouteHouseholdIds(pkg);
  const hasRoutes = pkg.routes.length > 0;
  const nameOf = (id: string): PkgHousehold | undefined => {
    const h = byId.get(id);
    if (h) return h;
    const q = queue.find((r) => r.householdId === id);
    if (q) return { id, memberNo: q.memberNo, displayName: q.displayName };
    const rec = pkg.records.find((r) => r.householdId === id);
    return rec ? { id, memberNo: rec.memberNo, displayName: rec.displayName } : undefined;
  };
  const mk = (h: PkgHousehold): CollectRow => ({
    household: h,
    offRoute: hasRoutes && !mine.has(h.id),
    ...cellOf(pkg, queue, h.id, date, session),
  });

  const routeRows = (route?.householdIds ?? [])
    .map(nameOf)
    .filter((h): h is PkgHousehold => !!h)
    .map(mk);
  const routeIds = new Set(routeRows.map((r) => r.household.id));
  // Güzergah dışı ama bu gün/sağım için SİZİN girdiğiniz haneler de listede kalır (toplam doğru olsun).
  const extraIds = new Set<string>();
  for (const q of queue) {
    if (q.collectionDate === date && q.session === session && !routeIds.has(q.householdId)) {
      extraIds.add(q.householdId);
    }
  }
  for (const r of pkg.records) {
    if (
      r.recordedByMe &&
      r.collectionDate === date &&
      r.session === session &&
      !routeIds.has(r.householdId)
    ) {
      extraIds.add(r.householdId);
    }
  }
  const extraRows = [...extraIds]
    .map(nameOf)
    .filter((h): h is PkgHousehold => !!h)
    .map((h) => ({ ...mk(h), offRoute: true }));

  const base = [...routeRows, ...extraRows];
  const entered = base.filter((r) => r.status === 'queued' || r.status === 'sent');
  const view: CollectView = {
    rows: base,
    remaining: routeRows.filter((r) => r.status === 'empty').length,
    routeTotal: routeRows.length,
    totalGrams: sumGrams(entered.map((r) => r.kg ?? '0')),
    hasRoutes,
  };
  const q = input.query?.trim();
  if (q) {
    view.rows = pkg.households.filter((h) => matchesQuery(h.memberNo, h.displayName, q)).map(mk);
  }
  return view;
}

/** Güzergahta, mevcut haneden SONRA gelen ilk girilmemiş hane (yoksa null). */
export function nextEmptyHousehold(input: {
  pkg: PackageData;
  queue: QueueRow[];
  routeId: string | null;
  date: string;
  session: Session;
  currentId: string;
}): PkgHousehold | null {
  const route = input.pkg.routes.find((r) => r.id === input.routeId) ?? input.pkg.routes[0];
  if (!route) return null;
  const ids = route.householdIds;
  const at = ids.indexOf(input.currentId);
  const byId = new Map(input.pkg.households.map((h) => [h.id, h]));
  for (const id of ids.slice(at + 1)) {
    const h = byId.get(id);
    if (!h) continue;
    if (cellOf(input.pkg, input.queue, id, input.date, input.session).status === 'empty') return h;
  }
  return null;
}

/**
 * Alışılmadık yüksek değer mi? Hanenin paketteki son kayıtlarının en büyüğünün `UNUSUAL_KG_FACTOR` katından fazlası;
 * kayıt yoksa `UNUSUAL_KG_WITHOUT_HISTORY` kg üstü.
 */
export function isUnusualKg(grams: number, householdId: string, pkg: PackageData | null): boolean {
  const history = (pkg?.records ?? [])
    .filter((r) => r.householdId === householdId)
    .map((r) => toGrams(r.kg));
  if (history.length === 0) return grams > UNUSUAL_KG_WITHOUT_HISTORY * 1000;
  return grams > Math.max(...history) * UNUSUAL_KG_FACTOR;
}

export interface HomeSummary {
  total: number;
  entered: number;
  pending: number;
  problems: number;
}

/** Ana sayfa kartı: bugünkü sağım için girilen / toplam hane, bekleyen ve sorunlu sayısı. */
export function homeSummary(
  pkg: PackageData | null,
  queue: QueueRow[],
  date: string,
  session: Session,
): HomeSummary {
  const pending = queue.filter((q) => q.status === 'pending').length;
  const problems = queue.filter((q) => q.status === 'problem').length;
  if (!pkg) return { total: 0, entered: 0, pending, problems };
  const ids = [...myRouteHouseholdIds(pkg)];
  const entered = ids.filter(
    (id) => cellOf(pkg, queue, id, date, session).status !== 'empty',
  ).length;
  return { total: ids.length, entered, pending, problems };
}
