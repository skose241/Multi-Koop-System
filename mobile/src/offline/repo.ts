import { provesNotWritten } from './errors';
import type { SqlDb, SqlExec, SqlParam } from './sqlite';
import type {
  NewQueueRow,
  OfflineProfile,
  PackageData,
  PkgRecord,
  ProblemKind,
  QueueRow,
  Session,
  Source,
} from './types';

interface PackageDbRow {
  downloaded_at: string;
  clock_offset_ms: number;
  server_today: string;
  max_backdate_days: number;
  max_kg: string;
  max_batch_size: number;
  routes: string;
  households: string;
  records: string;
}

interface QueueDbRow {
  client_id: string;
  user_id: string;
  household_id: string;
  member_no: string;
  display_name: string;
  collection_date: string;
  session: Session;
  kg: string;
  source: Source;
  device_reading_id: string | null;
  measured_at: string;
  created_at: string;
  status: 'pending' | 'problem';
  problem_kind: ProblemKind | null;
  attempts: number;
  send_started: number;
  maybe_written: number;
  last_error_code: string | null;
  last_error_message: string | null;
  existing_record_id: string | null;
  existing_kg: string | null;
  existing_recorded_by_me: number | null;
}

const toQueueRow = (r: QueueDbRow): QueueRow => ({
  clientId: r.client_id,
  userId: r.user_id,
  householdId: r.household_id,
  memberNo: r.member_no,
  displayName: r.display_name,
  collectionDate: r.collection_date,
  session: r.session,
  kg: r.kg,
  source: r.source,
  deviceReadingId: r.device_reading_id,
  measuredAt: r.measured_at,
  createdAt: r.created_at,
  status: r.status,
  problemKind: r.problem_kind,
  attempts: r.attempts,
  sendStarted: r.send_started === 1,
  maybeWritten: r.maybe_written === 1,
  lastErrorCode: r.last_error_code,
  lastErrorMessage: r.last_error_message,
  existingRecordId: r.existing_record_id,
  existingKg: r.existing_kg,
  existingRecordedByMe: r.existing_recorded_by_me === null ? null : r.existing_recorded_by_me === 1,
});

const placeholders = (n: number) => Array.from({ length: n }, () => '?').join(',');

/**
 * Gönderime işaretlenen satır. `resultUnknown`: satır daha ÖNCE de gönderilmeye başlanmış ve sonucu öğrenilememişti
 * (yanıt kayboldu, uygulama kapandı); sunucuda yazılı olabilir.
 */
export type MarkedRow = QueueRow & { resultUnknown: boolean };

export type InsertResult = { ok: true } | { ok: false; reason: 'duplicate' };

export interface ExistingInfo {
  id: string;
  kg: string;
  recordedByMe: boolean;
}

export type ResultOp = { clientId: string; record: PkgRecord | null } & (
  | { kind: 'sent' }
  | { kind: 'conflict'; existing: ExistingInfo | null; message: string }
  | { kind: 'error'; resolution: ErrorResolution }
);

export type ErrorResolution =
  | { kind: 'transient'; code: string | null; message: string }
  | { kind: 'permanent'; code: string | null; message: string }
  | { kind: 'unknown'; code: string | null; message: string };

/**
 * Yerel veritabanı erişimi. Kuyruk satırları HER ZAMAN `userId` ile süzülür: telefona başka biri girerse
 * önceki kullanıcının kayıtlarını göremez ve gönderemez.
 */
export class OfflineRepo {
  constructor(readonly db: SqlDb) {}

  // ---- çevrimdışı profil ----

  async getProfile(): Promise<OfflineProfile | null> {
    const r = await this.db.get<{ user_id: string; full_name: string }>(
      'SELECT user_id, full_name FROM offline_profile LIMIT 1',
    );
    return r ? { userId: r.user_id, fullName: r.full_name } : null;
  }

  /** Profili yazar; başka kullanıcının profili ve paketi silinir (kuyruk satırlarına DOKUNULMAZ). */
  async saveProfile(userId: string, fullName: string, savedAt: string): Promise<void> {
    await this.db.transaction(async (tx) => {
      await tx.run('DELETE FROM offline_profile WHERE user_id <> ?', [userId]);
      await tx.run('DELETE FROM package WHERE user_id <> ?', [userId]);
      await tx.run(
        'INSERT OR REPLACE INTO offline_profile (user_id, full_name, saved_at) VALUES (?, ?, ?)',
        [userId, fullName, savedAt],
      );
    });
  }

  /** Çıkış / oturum bitişi / izin kalkışı: paket (hane listesi) ve profil silinir. GÖNDERİLMEMİŞ KAYITLAR SİLİNMEZ. */
  async clearSessionData(): Promise<void> {
    await this.db.transaction(async (tx) => {
      await tx.run('DELETE FROM package');
      await tx.run('DELETE FROM offline_profile');
    });
    // Silinen hane listesi WAL dosyasında kalmasın (hatası çıkışı engellemez).
    try {
      await this.db.all('PRAGMA wal_checkpoint(TRUNCATE)');
    } catch {
      // önemsiz
    }
  }

  // ---- paket ----

  async getPackage(userId: string): Promise<PackageData | null> {
    const r = await this.db.get<PackageDbRow>('SELECT * FROM package WHERE user_id = ?', [userId]);
    if (!r) return null;
    try {
      return {
        downloadedAt: r.downloaded_at,
        clockOffsetMs: r.clock_offset_ms,
        serverToday: r.server_today,
        maxBackdateDays: r.max_backdate_days,
        maxKg: r.max_kg,
        maxBatchSize: r.max_batch_size,
        routes: JSON.parse(r.routes),
        households: JSON.parse(r.households),
        records: JSON.parse(r.records),
      };
    } catch {
      return null;
    }
  }

  /** Yeni paket eskisinin yerine TEK transaction'da geçer. */
  async savePackage(userId: string, p: PackageData): Promise<void> {
    await this.db.transaction(async (tx) => {
      await tx.run('DELETE FROM package WHERE user_id <> ?', [userId]);
      await tx.run(
        `INSERT OR REPLACE INTO package (user_id, downloaded_at, clock_offset_ms, server_today, max_backdate_days,
           max_kg, max_batch_size, routes, households, records) VALUES (?,?,?,?,?,?,?,?,?,?)`,
        [
          userId,
          p.downloadedAt,
          p.clockOffsetMs,
          p.serverToday,
          p.maxBackdateDays,
          p.maxKg,
          p.maxBatchSize,
          JSON.stringify(p.routes),
          JSON.stringify(p.households),
          JSON.stringify(p.records),
        ],
      );
    });
  }

  /** Sunucu kaydını yerel görünüme işler (aynı hane + gün + sağımın eski kaydı yerine geçer). Paket yoksa yapılmaz. */
  async upsertRecord(userId: string, record: PkgRecord): Promise<void> {
    await this.db.transaction((tx) => upsertRecordTx(tx, userId, record));
  }

  // ---- kuyruk ----

  async insertQueue(row: NewQueueRow): Promise<InsertResult> {
    try {
      await this.db.run(
        `INSERT INTO queue (client_id, user_id, household_id, member_no, display_name, collection_date, session,
           kg, source, device_reading_id, measured_at, created_at, status) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,'pending')`,
        [
          row.clientId,
          row.userId,
          row.householdId,
          row.memberNo,
          row.displayName,
          row.collectionDate,
          row.session,
          row.kg,
          row.source,
          row.deviceReadingId,
          row.measuredAt,
          row.createdAt,
        ],
      );
      return { ok: true };
    } catch (e) {
      // "Zaten var" yalnızca hücre gerçekten doluysa söylenir; başka her hata yazma hatasıdır ve gizlenmez.
      // (Hata metnine bakılmaz: metin cihaza ve sürüme göre değişebilir.)
      const existing = await this.db.get<{ client_id: string }>(
        `SELECT client_id FROM queue WHERE user_id = ? AND household_id = ? AND collection_date = ? AND session = ?`,
        [row.userId, row.householdId, row.collectionDate, row.session],
      );
      if (existing && existing.client_id !== row.clientId)
        return { ok: false, reason: 'duplicate' };
      throw e;
    }
  }

  async listQueue(userId: string): Promise<QueueRow[]> {
    const rows = await this.db.all<QueueDbRow>(
      'SELECT * FROM queue WHERE user_id = ? ORDER BY created_at, client_id',
      [userId],
    );
    return rows.map(toQueueRow);
  }

  async getQueueRow(userId: string, clientId: string): Promise<QueueRow | null> {
    const r = await this.db.get<QueueDbRow>(
      'SELECT * FROM queue WHERE user_id = ? AND client_id = ?',
      [userId, clientId],
    );
    return r ? toQueueRow(r) : null;
  }

  /**
   * Gönderilmemiş satırın kg'ını değiştirir. KOŞULLU UPDATE: satır bu arada gönderilmeye başladıysa 0 satır
   * etkilenir (false döner); düzenleme ile gönderime başlama yarışı veritabanında kapanır.
   */
  async updateUnsent(
    userId: string,
    clientId: string,
    v: { kg: string; source: Source; deviceReadingId: string | null; measuredAt: string },
  ): Promise<boolean> {
    const r = await this.db.run(
      `UPDATE queue SET kg = ?, source = ?, device_reading_id = ?, measured_at = ?
       WHERE user_id = ? AND client_id = ? AND status = 'pending' AND send_started = 0`,
      [v.kg, v.source, v.deviceReadingId, v.measuredAt, userId, clientId],
    );
    return r.changes > 0;
  }

  async deleteUnsent(userId: string, clientId: string): Promise<boolean> {
    const r = await this.db.run(
      `DELETE FROM queue WHERE user_id = ? AND client_id = ? AND status = 'pending' AND send_started = 0`,
      [userId, clientId],
    );
    return r.changes > 0;
  }

  /** "Anladım": sorunlu satırı kapatır. */
  async dismissProblem(userId: string, clientId: string): Promise<boolean> {
    const r = await this.db.run(
      `DELETE FROM queue WHERE user_id = ? AND client_id = ? AND status = 'problem'`,
      [userId, clientId],
    );
    return r.changes > 0;
  }

  /** "Tekrar gönder": çakışma dışındaki sorunlu satır yeniden beklemeye alınır. */
  async retryProblem(userId: string, clientId: string): Promise<boolean> {
    const r = await this.db.run(
      `UPDATE queue SET status = 'pending', problem_kind = NULL, send_started = maybe_written, last_error_code = NULL,
         last_error_message = NULL WHERE user_id = ? AND client_id = ? AND status = 'problem' AND problem_kind <> 'conflict'`,
      [userId, clientId],
    );
    return r.changes > 0;
  }

  async listSendable(userId: string): Promise<QueueRow[]> {
    const rows = await this.db.all<QueueDbRow>(
      `SELECT * FROM queue WHERE user_id = ? AND status = 'pending' ORDER BY send_started DESC, created_at, client_id`,
      [userId],
    );
    return rows.map(toQueueRow);
  }

  /**
   * Gönderimden HEMEN önce: satırlar "gönderilmeye başlandı" diye kalıcı işaretlenir ve işaretlenmiş hâlleri
   * (işaretten SONRAKİ değerleriyle) döndürülür. Yalnızca bu satırlar gönderilir.
   */
  async markSending(userId: string, clientIds: string[]): Promise<MarkedRow[]> {
    if (clientIds.length === 0) return [];
    return this.db.transaction(async (tx) => {
      const ph = placeholders(clientIds.length);
      // Daha önce başlatılmış (sonucu öğrenilmemiş) satır "yazılı olabilir" diye KALICI işaretlenir (SET ifadeleri eski değerleri görür).
      await tx.run(
        `UPDATE queue SET maybe_written = CASE WHEN send_started = 1 THEN 1 ELSE maybe_written END,
           send_started = 1, attempts = attempts + 1
         WHERE user_id = ? AND status = 'pending' AND client_id IN (${ph})`,
        [userId, ...clientIds],
      );
      const rows = await tx.all<QueueDbRow>(
        `SELECT * FROM queue WHERE user_id = ? AND status = 'pending' AND send_started = 1 AND client_id IN (${ph})
         ORDER BY created_at, client_id`,
        [userId, ...clientIds],
      );
      return rows.map((r) => ({ ...toQueueRow(r), resultUnknown: r.maybe_written === 1 }));
    });
  }

  /**
   * Sunucu isteği işlemedi (401/403/400...): "gönderilmeye başlandı" işareti kalkar, satır yeniden değiştirilebilir.
   * `maybe_written` satırların işareti KALKMAZ: önceki denemesinin sonucu bilinmeyen satır sunucuda yazılı olabilir;
   * işareti kalkarsa kullanıcı onu silebilir ya da değiştirebilirdi.
   */
  async releaseSending(userId: string, clientIds: string[], error?: ErrorNote): Promise<void> {
    if (clientIds.length === 0) return;
    await this.db.run(
      `UPDATE queue SET send_started = maybe_written, last_error_code = COALESCE(?, last_error_code),
         last_error_message = COALESCE(?, last_error_message)
       WHERE user_id = ? AND status = 'pending' AND client_id IN (${placeholders(clientIds.length)})`,
      [error?.code ?? null, error?.message ?? null, userId, ...clientIds],
    );
  }

  /** Sonuç bilinmiyor (ağ/5xx): işaret KALIR, yalnızca son hata notu yazılır. */
  async noteFailure(userId: string, clientIds: string[], error: ErrorNote): Promise<void> {
    if (clientIds.length === 0) return;
    await this.db.run(
      `UPDATE queue SET maybe_written = 1, last_error_code = ?, last_error_message = ?
       WHERE user_id = ? AND status = 'pending' AND client_id IN (${placeholders(clientIds.length)})`,
      [error.code, error.message, userId, ...clientIds],
    );
  }

  /**
   * Toplu sonuçları TEK transaction'da işler (paket kayıt listesi bir kez okunur/yazılır). Her satır kendi savepoint'inde:
   * bir satırın yazılamaması diğerlerini geri almaz. Yazılamayan satırların clientId'leri döner (bekler; sonraki turda
   * aynı clientId ile tekrar gönderilir, sunucu AlreadyExisted döner).
   */
  async applyResults(userId: string, ops: ResultOp[]): Promise<string[]> {
    if (ops.length === 0) return [];
    return this.db.transaction(async (tx) => {
      const pkg = await tx.get<{ records: string }>(
        'SELECT records FROM package WHERE user_id = ?',
        [userId],
      );
      let records: PkgRecord[] | null = null;
      if (pkg) {
        try {
          records = JSON.parse(pkg.records) as PkgRecord[];
        } catch {
          records = [];
        }
      }
      let dirty = false;
      const failed: string[] = [];
      let n = 0;
      for (const op of ops) {
        const sp = `res_${n++}`;
        await tx.exec(`SAVEPOINT ${sp}`);
        try {
          switch (op.kind) {
            case 'sent':
              await tx.run('DELETE FROM queue WHERE user_id = ? AND client_id = ?', [
                userId,
                op.clientId,
              ]);
              break;
            case 'conflict': {
              const e = op.existing;
              await tx.run(
                `UPDATE queue SET status = 'problem', problem_kind = 'conflict', send_started = 0, maybe_written = 0,
                   last_error_code = 'milk_record_exists', last_error_message = ?,
                   existing_record_id = ?, existing_kg = ?, existing_recorded_by_me = ?
                 WHERE user_id = ? AND client_id = ?`,
                [
                  op.message,
                  e?.id ?? null,
                  e?.kg ?? null,
                  e ? (e.recordedByMe ? 1 : 0) : null,
                  userId,
                  op.clientId,
                ],
              );
              break;
            }
            case 'error': {
              const r = op.resolution;
              const status = r.kind === 'transient' ? 'pending' : 'problem';
              const kind =
                r.kind === 'permanent' ? 'rejected' : r.kind === 'unknown' ? 'unknown' : null;
              // İşaretler yalnızca kod, kaydın sunucuda olmadığını kanıtlıyorsa kalkar (bkz. provesNotWritten).
              const keep = provesNotWritten(r.code) ? 0 : 1;
              await tx.run(
                `UPDATE queue SET status = ?, problem_kind = ?, send_started = maybe_written * ?, maybe_written = maybe_written * ?,
                   last_error_code = ?, last_error_message = ? WHERE user_id = ? AND client_id = ?`,
                [status, kind, keep, keep, r.code, r.message, userId, op.clientId],
              );
              break;
            }
          }
          await tx.exec(`RELEASE ${sp}`);
          if (records && op.record) {
            const rec = op.record;
            records = [
              ...records.filter(
                (x) =>
                  x.id !== rec.id &&
                  !(
                    x.householdId === rec.householdId &&
                    x.collectionDate === rec.collectionDate &&
                    x.session === rec.session
                  ),
              ),
              rec,
            ];
            dirty = true;
          }
        } catch {
          try {
            await tx.exec(`ROLLBACK TO ${sp}`);
            await tx.exec(`RELEASE ${sp}`);
          } catch {
            throw new Error('savepoint geri alınamadı');
          }
          failed.push(op.clientId);
        }
      }
      if (dirty && records) {
        // Paket görünümü yazılamazsa satırlar yine de kapanır; paket sonraki indirmede düzelir.
        try {
          await tx.exec('SAVEPOINT pkg_write');
          await tx.run('UPDATE package SET records = ? WHERE user_id = ?', [
            JSON.stringify(records),
            userId,
          ]);
          await tx.exec('RELEASE pkg_write');
        } catch {
          await tx.exec('ROLLBACK TO pkg_write');
          await tx.exec('RELEASE pkg_write');
        }
      }
      return failed;
    });
  }

  /** Tek çakışma sonucu (applyResults'un kısayolu). */
  async resolveConflict(
    userId: string,
    clientId: string,
    existing: ExistingInfo | null,
    existingRecord: PkgRecord | null,
    message: string,
  ): Promise<void> {
    await this.applyResults(userId, [
      { kind: 'conflict', clientId, existing, record: existingRecord, message },
    ]);
  }

  /** Tek kayıt hatası sonucu (applyResults'un kısayolu). */
  async resolveError(userId: string, clientId: string, resolution: ErrorResolution): Promise<void> {
    await this.applyResults(userId, [{ kind: 'error', clientId, record: null, resolution }]);
  }

  /**
   * Tüm istek gerçekten reddedildi (400) ve tek satır kaldı: satır sorunlu görünür. Sonucu bilinmeyen (`maybe_written`)
   * satırın işareti KALKMAZ: sunucuda yazılı olabilir.
   */
  async rejectRequest(userId: string, clientId: string, code: string, message: string) {
    await this.db.run(
      `UPDATE queue SET status = 'problem', problem_kind = 'unknown', send_started = maybe_written,
         last_error_code = ?, last_error_message = ? WHERE user_id = ? AND client_id = ?`,
      [code, message, userId, clientId],
    );
  }

  async countUnsent(userId?: string): Promise<{ pending: number; problem: number }> {
    const where = userId ? 'WHERE user_id = ?' : '';
    const rows = await this.db.all<{ status: string; n: number }>(
      `SELECT status, COUNT(*) AS n FROM queue ${where} GROUP BY status`,
      userId ? [userId] : [],
    );
    const n = (s: string) => rows.find((r) => r.status === s)?.n ?? 0;
    return { pending: n('pending'), problem: n('problem') };
  }

  // ---- meta ----

  async getMeta(key: string): Promise<string | null> {
    const r = await this.db.get<{ value: string }>('SELECT value FROM meta WHERE key = ?', [key]);
    return r?.value ?? null;
  }

  async setMeta(key: string, value: string): Promise<void> {
    await this.db.run('INSERT OR REPLACE INTO meta (key, value) VALUES (?, ?)', [key, value]);
  }
}

export interface ErrorNote {
  code: string | null;
  message: string | null;
}

export const lastSyncKey = (userId: string) => `last_sync:${userId}`;

async function upsertRecordTx(tx: SqlExec, userId: string, record: PkgRecord): Promise<void> {
  const r = await tx.get<{ records: string }>('SELECT records FROM package WHERE user_id = ?', [
    userId,
  ]);
  if (!r) return;
  let records: PkgRecord[];
  try {
    records = JSON.parse(r.records) as PkgRecord[];
  } catch {
    records = [];
  }
  const params: SqlParam[] = [
    JSON.stringify([
      ...records.filter(
        (x) =>
          x.id !== record.id &&
          !(
            x.householdId === record.householdId &&
            x.collectionDate === record.collectionDate &&
            x.session === record.session
          ),
      ),
      record,
    ]),
    userId,
  ];
  await tx.run('UPDATE package SET records = ? WHERE user_id = ?', params);
}
