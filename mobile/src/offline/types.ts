export type Session = 'Morning' | 'Evening';
export type Source = 'Device' | 'Manual';

export interface PkgHousehold {
  id: string;
  memberNo: string;
  displayName: string;
}

export interface PkgRoute {
  id: string;
  name: string;
  householdIds: string[];
}

export interface PkgRecord {
  id: string;
  clientId: string | null;
  householdId: string;
  memberNo: string;
  displayName: string;
  collectionDate: string;
  session: Session;
  /** Kanonik ondalık metin (ör. "12.5"). */
  kg: string;
  recordedByMe: boolean;
  isOffRoute: boolean;
  isCorrected: boolean;
  canCorrect: boolean;
}

export interface PackageData {
  /** Sunucu saatine göre indirme zamanı (ISO). */
  downloadedAt: string;
  /** Sunucu saati - telefon saati (ms). */
  clockOffsetMs: number;
  serverToday: string;
  maxBackdateDays: number;
  maxKg: string;
  maxBatchSize: number;
  routes: PkgRoute[];
  households: PkgHousehold[];
  records: PkgRecord[];
}

export type QueueStatus = 'pending' | 'problem';
/** conflict: sunucuda başka değer var; rejected: sunucu kalıcı reddetti; unknown: bilinmeyen hata. */
export type ProblemKind = 'conflict' | 'rejected' | 'unknown';

export interface QueueRow {
  clientId: string;
  userId: string;
  householdId: string;
  memberNo: string;
  displayName: string;
  collectionDate: string;
  session: Session;
  kg: string;
  source: Source;
  deviceReadingId: string | null;
  measuredAt: string;
  createdAt: string;
  status: QueueStatus;
  problemKind: ProblemKind | null;
  attempts: number;
  /** Gönderime başlandı: sunucuya yazılmış olabilir, sonuç bilinmeden değiştirilemez. */
  sendStarted: boolean;
  /**
   * Sunucuda yazılı OLABİLİR (önceki denemenin sonucu bilinmiyor). Sunucudan bu clientId için KESİN sonuç gelene
   * kadar kalıcıdır: işaret kalkmaz, satır değiştirilemez, "Tekrar gönder" bunu sıfırlamaz.
   */
  maybeWritten: boolean;
  lastErrorCode: string | null;
  lastErrorMessage: string | null;
  existingRecordId: string | null;
  existingKg: string | null;
  existingRecordedByMe: boolean | null;
}

export interface OfflineProfile {
  userId: string;
  fullName: string;
}

export type NewQueueRow = Pick<
  QueueRow,
  | 'clientId'
  | 'userId'
  | 'householdId'
  | 'memberNo'
  | 'displayName'
  | 'collectionDate'
  | 'session'
  | 'kg'
  | 'source'
  | 'deviceReadingId'
  | 'measuredAt'
  | 'createdAt'
>;
