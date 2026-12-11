import { DatabaseSync } from 'node:sqlite';
import type { RawDb } from '../offline/sqlite';

/** Testlerde yazma hatası benzetimi: `failWrites` kadar INSERT/UPDATE/DELETE (isteğe bağlı eşleşen) hata verir. */
export const sqliteFaults: { failWrites: number; match: RegExp | null } = {
  failWrites: 0,
  match: null,
};

function maybeFail(sql: string) {
  if (
    sqliteFaults.failWrites > 0 &&
    /^\s*(INSERT|UPDATE|DELETE)/i.test(sql) &&
    (!sqliteFaults.match || sqliteFaults.match.test(sql))
  ) {
    sqliteFaults.failWrites -= 1;
    throw new Error('disk I/O error (test)');
  }
}

/** Node'un gerçek SQLite motorunu `RawDb` arayüzüne bağlar (sahte dizi DEĞİL). */
export function nodeRawDb(db: DatabaseSync): RawDb {
  return {
    exec: async (sql) => {
      db.exec(sql);
    },
    run: async (sql, params) => {
      maybeFail(sql);
      return { changes: Number(db.prepare(sql).run(...params).changes) };
    },
    all: async <T>(sql: string, params: (string | number | null)[]) =>
      db.prepare(sql).all(...params) as T[],
  };
}
