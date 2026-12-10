import * as SecureStore from 'expo-secure-store';

// Yalnızca refresh ve cihaz belirteci kalıcıdır; access token bellekte tutulur (session.ts).
const REFRESH_KEY = 'mk_refresh_token';
const DEVICE_KEY = 'mk_device_token';

/**
 * SecureStore işlemleri eşzamansızdır; bu yüzden TÜM okuma/yazma/silme işlemleri tek sıraya alınır.
 * Böylece daha önce başlamış bir yazma, sonradan istenen temizliğin ya da yeni girişin yazmasının
 * önüne geçemez: son söz her zaman en son sıraya girene aittir.
 *
 * Yanıt vermeyen depo uygulamayı kilitlemesin diye ÇAĞIRAN en çok `STORAGE_TIMEOUT_MS` bekler, sonra hata alır.
 * Sıra ise gerçek işlemin bitmesini beklemeyi sürdürür; geç biten yazma yine sonraki temizliğin önüne geçemez.
 */
export const STORAGE_TIMEOUT_MS = 10_000;
let tail: Promise<unknown> = Promise.resolve();
function exclusive<T>(fn: () => Promise<T>): Promise<T> {
  const run = tail.then(fn);
  tail = run.catch(() => undefined);
  return new Promise<T>((resolve, reject) => {
    const timer = setTimeout(
      () => reject(new Error('Güvenli depo yanıt vermiyor')),
      STORAGE_TIMEOUT_MS,
    );
    run.then(resolve, reject).finally(() => clearTimeout(timer));
  });
}

/** Sıraya girmeden doğrudan depo erişimi: yalnızca `exclusive` içinde kullanılır. */
export const rawStorage = {
  getRefresh: () => SecureStore.getItemAsync(REFRESH_KEY),
  setRefresh: (value: string) => SecureStore.setItemAsync(REFRESH_KEY, value),
  clearRefresh: () => SecureStore.deleteItemAsync(REFRESH_KEY),
  setDevice: (value: string) => SecureStore.setItemAsync(DEVICE_KEY, value),
  clearDevice: () => SecureStore.deleteItemAsync(DEVICE_KEY),
};

export const tokenStorage = {
  exclusive,
  getRefresh: () => exclusive(rawStorage.getRefresh),
  /**
   * Okuma hatasında bir kez daha dener; yine olmazsa HATA FIRLATIR (null dönmez).
   * null yalnızca belirteç gerçekten yoksa döner.
   */
  getRefreshReliable: () =>
    exclusive(async () => {
      try {
        return await rawStorage.getRefresh();
      } catch {
        return await rawStorage.getRefresh();
      }
    }),
  setRefresh: (value: string) => exclusive(() => rawStorage.setRefresh(value)),
  clearRefresh: () => exclusive(rawStorage.clearRefresh),
  getDevice: () => exclusive(() => SecureStore.getItemAsync(DEVICE_KEY)),
  setDevice: (value: string) => exclusive(() => rawStorage.setDevice(value)),
  clearDevice: () => exclusive(rawStorage.clearDevice),
  /** Yerel temizlik: silme hatası sessiz geçer; yalnızca depo hiç yanıt vermezse (zaman aşımı) hata fırlatır. */
  clearAll: () =>
    exclusive(async () => {
      await Promise.allSettled([rawStorage.clearRefresh(), rawStorage.clearDevice()]);
    }),
};
