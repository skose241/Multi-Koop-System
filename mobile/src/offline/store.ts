import { openExpoDb } from './expoDb';
import { OfflineRepo } from './repo';
import { migrate } from './schema';
import type { SqlDb } from './sqlite';

/**
 * Tek veritabanı örneği (uygulama boyunca). Açılış ya da migration başarısız olursa hata fırlatır ve bir sonraki
 * çağrıda yeniden denenir; çağıranlar hatayı yutmalı (uygulama süt toplama dışında çalışmaya devam eder).
 */
let opening: Promise<OfflineRepo> | null = null;
let opener: () => Promise<SqlDb> = () => openExpoDb();

export function getOfflineStore(): Promise<OfflineRepo> {
  if (!opening) {
    opening = (async () => {
      const db = await opener();
      await migrate(db);
      return new OfflineRepo(db);
    })();
    opening.catch(() => {
      opening = null;
    });
  }
  return opening;
}

/** Testler: örneği bırakır ("uygulama yeniden başladı"); isteğe bağlı olarak veritabanı açıcıyı değiştirir. */
export function resetOfflineStore(newOpener?: () => Promise<SqlDb>): void {
  opening = null;
  if (newOpener) opener = newOpener;
}
