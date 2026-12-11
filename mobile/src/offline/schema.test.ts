import { DatabaseSync } from 'node:sqlite';
import { nodeRawDb, sqliteFaults } from '../test/nodeSqlite';
import { MIGRATIONS, SchemaTooNewError, migrate } from './schema';
import { SqlDb } from './sqlite';

const version = async (db: SqlDb) =>
  (await db.get<{ user_version: number }>('PRAGMA user_version'))!.user_version;
const mk = () => {
  const raw = new DatabaseSync(':memory:');
  return { raw, db: new SqlDb(nodeRawDb(raw)) };
};

afterEach(() => {
  sqliteFaults.failWrites = 0;
  sqliteFaults.match = null;
});

describe('migration', () => {
  it('boş veritabanını güncel sürüme getirir; ikinci çalıştırma bir şey yapmaz', async () => {
    const { db } = mk();
    expect(await version(db)).toBe(0);
    await migrate(db);
    expect(await version(db)).toBe(MIGRATIONS[MIGRATIONS.length - 1]!.version);
    const tables = await db.all<{ name: string }>(
      "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name",
    );
    expect(tables.map((t) => t.name)).toEqual(
      expect.arrayContaining(['meta', 'offline_profile', 'package', 'queue']),
    );
    await migrate(db);
    expect(await version(db)).toBe(1);
  });

  it('eski sürümdeki veri korunarak yeni sürüme geçer', async () => {
    const { db } = mk();
    await migrate(db);
    await db.run(
      `INSERT INTO queue (client_id, user_id, household_id, member_no, display_name, collection_date, session,
         kg, source, measured_at, created_at, status) VALUES ('c1','u','h','1','Ad','2026-12-10','Morning','12.5','Manual','t','t','pending')`,
    );
    const v2 = [...MIGRATIONS, { version: 2, sql: 'ALTER TABLE queue ADD COLUMN note TEXT;' }];
    await migrate(db, v2);
    expect(await version(db)).toBe(2);
    const row = await db.get<{ kg: string; note: string | null }>('SELECT kg, note FROM queue');
    expect(row).toEqual({ kg: '12.5', note: null });
  });

  it('başarısız migration tamamen geri alınır (yarım şema ve sürüm değişmez)', async () => {
    const { db } = mk();
    await migrate(db);
    const bad = [
      ...MIGRATIONS,
      {
        version: 2,
        sql: 'ALTER TABLE queue ADD COLUMN a TEXT; ALTER TABLE yok_boyle_tablo ADD COLUMN b TEXT;',
      },
    ];
    await expect(migrate(db, bad)).rejects.toThrow();
    expect(await version(db)).toBe(1);
    const cols = await db.all<{ name: string }>('PRAGMA table_info(queue)');
    expect(cols.map((c) => c.name)).not.toContain('a');
  });

  it('uygulamadan YENİ sürümle yazılmış veritabanına dokunulmaz', async () => {
    const { db } = mk();
    await db.exec('PRAGMA user_version = 9');
    await expect(migrate(db)).rejects.toBeInstanceOf(SchemaTooNewError);
    expect(await version(db)).toBe(9);
    expect(await db.all("SELECT name FROM sqlite_master WHERE type = 'table'")).toEqual([]);
  });

  it('kg metin olarak saklanır (REAL değil)', async () => {
    const { db } = mk();
    await migrate(db);
    const cols = await db.all<{ name: string; type: string }>('PRAGMA table_info(queue)');
    expect(cols.find((c) => c.name === 'kg')?.type).toBe('TEXT');
    expect(cols.map((c) => c.name).join(' ')).not.toMatch(/tc|phone|pin|token/i);
  });
});
