import { openDatabaseAsync } from 'expo-sqlite';
import { SqlDb, type RawDb } from './sqlite';

export const DB_NAME = 'multikoop-offline.db';

/** `expo-sqlite` veritabanını açar. WAL + FULL senkron: kayıt güç kesilse de kaybolmasın. */
export async function openExpoDb(name: string = DB_NAME): Promise<SqlDb> {
  const db = await openDatabaseAsync(name);
  const raw: RawDb = {
    exec: (sql) => db.execAsync(sql),
    run: async (sql, params) => ({ changes: (await db.runAsync(sql, params)).changes }),
    all: <T>(sql: string, params: (string | number | null)[]) => db.getAllAsync<T>(sql, params),
  };
  await raw.exec(
    'PRAGMA journal_mode = WAL; PRAGMA synchronous = FULL; PRAGMA secure_delete = ON;',
  );
  return new SqlDb(raw);
}
