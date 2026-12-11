import { DatabaseSync } from 'node:sqlite';
import { nodeRawDb, sqliteFaults } from './nodeSqlite';

/** `expo-sqlite` yerine, Node'un gerçek SQLite'ı (bellekte). Aynı ada açılan bağlantılar aynı veriyi görür ("yeniden başlatma"). */
const databases = new Map<string, DatabaseSync>();

export function resetSqliteMock() {
  for (const db of databases.values()) {
    try {
      db.close();
    } catch {
      // zaten kapalı
    }
  }
  databases.clear();
  sqliteFaults.failWrites = 0;
  sqliteFaults.match = null;
}

export async function openDatabaseAsync(name: string) {
  let db = databases.get(name);
  if (!db) {
    db = new DatabaseSync(':memory:');
    databases.set(name, db);
  }
  const raw = nodeRawDb(db);
  return {
    execAsync: (sql: string) => raw.exec(sql),
    runAsync: (sql: string, params: (string | number | null)[] = []) => raw.run(sql, params),
    getAllAsync: <T>(sql: string, params: (string | number | null)[] = []) =>
      raw.all<T>(sql, params),
    closeAsync: async () => undefined,
  };
}
