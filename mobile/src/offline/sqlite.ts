/**
 * Yerel veritabanı için ince arayüz. Üretimde `expo-sqlite`, testlerde Node'un `node:sqlite` modülü bu arayüze
 * bağlanır; böylece testler SAHTE bir dizi değil GERÇEK SQLite üzerinde çalışır.
 */
export type SqlParam = string | number | null;

export interface RawDb {
  exec(sql: string): Promise<void>;
  run(sql: string, params: SqlParam[]): Promise<{ changes: number }>;
  all<T>(sql: string, params: SqlParam[]): Promise<T[]>;
}

export interface SqlExec {
  exec(sql: string): Promise<void>;
  run(sql: string, params?: SqlParam[]): Promise<{ changes: number }>;
  all<T>(sql: string, params?: SqlParam[]): Promise<T[]>;
  get<T>(sql: string, params?: SqlParam[]): Promise<T | undefined>;
}

function execOn(raw: RawDb): SqlExec {
  return {
    exec: (sql) => raw.exec(sql),
    run: (sql, params = []) => raw.run(sql, params),
    all: (sql, params = []) => raw.all(sql, params),
    get: async <T>(sql: string, params: SqlParam[] = []) => (await raw.all<T>(sql, params))[0],
  };
}

/**
 * Tek bağlantı üzerinde TÜM işlemleri sıraya alır (eşzamansız çağrılar bir transaction'ın ortasına giremez).
 * `transaction` içinde yalnızca verilen `tx` kullanılmalıdır; dışarıdaki `SqlDb` çağrısı sırada bekler (kilitlenir).
 */
export class SqlDb implements SqlExec {
  private tail: Promise<unknown> = Promise.resolve();
  private readonly direct: SqlExec;

  constructor(private readonly raw: RawDb) {
    this.direct = execOn(raw);
  }

  private enqueue<T>(fn: () => Promise<T>): Promise<T> {
    const run = this.tail.then(fn);
    this.tail = run.catch(() => undefined);
    return run;
  }

  exec(sql: string) {
    return this.enqueue(() => this.direct.exec(sql));
  }
  run(sql: string, params: SqlParam[] = []) {
    return this.enqueue(() => this.direct.run(sql, params));
  }
  all<T>(sql: string, params: SqlParam[] = []) {
    return this.enqueue(() => this.direct.all<T>(sql, params));
  }
  get<T>(sql: string, params: SqlParam[] = []) {
    return this.enqueue(() => this.direct.get<T>(sql, params));
  }

  /** Hepsi ya da hiçbiri: `fn` hata verirse (ya da COMMIT başarısız olursa) geri alınır. */
  transaction<T>(fn: (tx: SqlExec) => Promise<T>): Promise<T> {
    return this.enqueue(async () => {
      await this.raw.exec('BEGIN IMMEDIATE');
      try {
        const result = await fn(this.direct);
        await this.raw.exec('COMMIT');
        return result;
      } catch (e) {
        try {
          await this.raw.exec('ROLLBACK');
        } catch {
          // bağlantı zaten geri almış olabilir
        }
        throw e;
      }
    });
  }
}
