import type { MilkCollectorPackageDto } from '../api/generated/model';
import { normalizeDecimal } from './kg';
import { computeOffset } from './clock';
import type { PackageData } from './types';

/**
 * Sunucu paketini yerel biçime çevirir. Saat farkı, istek süresinin ortası esas alınarak hesaplanır; indirme zamanı
 * sunucu saatine göredir.
 */
export function toPackageData(
  dto: MilkCollectorPackageDto,
  requestStartMs: number,
  receivedMs: number,
): PackageData {
  return {
    downloadedAt: dto.serverTime,
    clockOffsetMs: computeOffset(dto.serverTime, requestStartMs, receivedMs),
    serverToday: dto.today,
    maxBackdateDays: Number(dto.maxBackdateDays),
    maxKg: normalizeDecimal(dto.maxKgPerSession),
    maxBatchSize: Number(dto.maxBatchSize),
    routes: dto.routes.map((r) => ({ id: r.id, name: r.name, householdIds: [...r.householdIds] })),
    households: dto.households.map((h) => ({
      id: h.id,
      memberNo: h.memberNo,
      displayName: h.displayName,
    })),
    records: dto.records.map((r) => ({
      id: r.id,
      clientId: r.clientId,
      householdId: r.householdId,
      memberNo: r.memberNo,
      displayName: r.displayName,
      collectionDate: r.collectionDate,
      session: r.session,
      kg: normalizeDecimal(r.kg),
      recordedByMe: r.recordedByMe,
      isOffRoute: r.isOffRoute,
      isCorrected: r.isCorrected,
      canCorrect: r.canCorrect,
    })),
  };
}
