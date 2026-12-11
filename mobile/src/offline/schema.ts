import type { SqlDb } from './sqlite';

export interface Migration {
  version: number;
  sql: string;
}

/**
 * Sürüm 1. Kg her yerde METİN olarak saklanır (kayan nokta yok). TC, telefon, PIN ve belirteç bu veritabanına YAZILMAZ.
 * `queue`: aynı kullanıcı + hane + gün + sağım için tek satır (tekil dizin; çift dokunuşu veritabanı seviyesinde engeller).
 */
const V1 = `
CREATE TABLE package (
  user_id TEXT PRIMARY KEY NOT NULL,
  downloaded_at TEXT NOT NULL,
  clock_offset_ms INTEGER NOT NULL,
  server_today TEXT NOT NULL,
  max_backdate_days INTEGER NOT NULL,
  max_kg TEXT NOT NULL,
  max_batch_size INTEGER NOT NULL,
  routes TEXT NOT NULL,
  households TEXT NOT NULL,
  records TEXT NOT NULL
);
CREATE TABLE offline_profile (
  user_id TEXT PRIMARY KEY NOT NULL,
  full_name TEXT NOT NULL,
  saved_at TEXT NOT NULL
);
CREATE TABLE queue (
  client_id TEXT PRIMARY KEY NOT NULL,
  user_id TEXT NOT NULL,
  household_id TEXT NOT NULL,
  member_no TEXT NOT NULL,
  display_name TEXT NOT NULL,
  collection_date TEXT NOT NULL,
  session TEXT NOT NULL CHECK (session IN ('Morning', 'Evening')),
  kg TEXT NOT NULL,
  source TEXT NOT NULL CHECK (source IN ('Device', 'Manual')),
  device_reading_id TEXT,
  measured_at TEXT NOT NULL,
  created_at TEXT NOT NULL,
  status TEXT NOT NULL CHECK (status IN ('pending', 'problem')),
  problem_kind TEXT,
  attempts INTEGER NOT NULL DEFAULT 0,
  send_started INTEGER NOT NULL DEFAULT 0,
  maybe_written INTEGER NOT NULL DEFAULT 0,
  last_error_code TEXT,
  last_error_message TEXT,
  existing_record_id TEXT,
  existing_kg TEXT,
  existing_recorded_by_me INTEGER
);
CREATE UNIQUE INDEX queue_cell ON queue (user_id, household_id, collection_date, session);
CREATE INDEX queue_user_status ON queue (user_id, status);
CREATE TABLE meta (
  key TEXT PRIMARY KEY NOT NULL,
  value TEXT NOT NULL
);
`;

export const MIGRATIONS: Migration[] = [{ version: 1, sql: V1 }];

/** Veritabanı bu uygulamadan DAHA YENİ bir sürümle yazılmış: dokunulmaz (kayıt bozulmasın). */
export class SchemaTooNewError extends Error {
  constructor(
    readonly found: number,
    readonly supported: number,
  ) {
    super(
      `Yerel veritabanı sürümü (${found}) bu uygulamanın desteklediğinden (${supported}) yeni.`,
    );
    this.name = 'SchemaTooNewError';
  }
}

/** Eksik sürümleri sırayla uygular; her sürüm tek transaction'dır (SQL + `user_version` birlikte geri alınır). */
export async function migrate(db: SqlDb, migrations: Migration[] = MIGRATIONS): Promise<number> {
  const sorted = [...migrations].sort((a, b) => a.version - b.version);
  const target = sorted[sorted.length - 1]?.version ?? 0;
  const row = await db.get<{ user_version: number }>('PRAGMA user_version');
  const current = row?.user_version ?? 0;
  if (current > target) throw new SchemaTooNewError(current, target);
  for (const m of sorted) {
    if (m.version <= current) continue;
    await db.transaction(async (tx) => {
      await tx.exec(m.sql);
      await tx.exec(`PRAGMA user_version = ${Math.trunc(m.version)}`);
    });
  }
  return target;
}
