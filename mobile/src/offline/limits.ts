/** Süt toplama ile ilgili istemci eşikleri (tek yerde). */

/** Kayıt yoksa bu değerin üstü "alışılmadık yüksek" sayılır ve onay istenir (kg). */
export const UNUSUAL_KG_WITHOUT_HISTORY = 200;
/** Hanenin paketteki son kayıtlarının en büyüğünün bu katından fazlası "alışılmadık yüksek" sayılır. */
export const UNUSUAL_KG_FACTOR = 2;
/** Bu saatten (Türkiye) önce sabah, sonra akşam sağımı varsayılır. */
export const EVENING_STARTS_AT_HOUR = 14;
/** Paket yoksa toplu istek boyutu (sunucu `maxBatchSize` verince onu kullanır). */
export const DEFAULT_BATCH_SIZE = 50;
/** Başarısız eşitleme sonrası yeniden deneme aralıkları (sn); sonuncusu tekrarlanır. */
export const RETRY_DELAYS_SEC = [15, 30, 60, 120, 300];
/** Paket yenileme en sık bu aralıkta (ms), zorlanmadıkça. */
export const PACKAGE_REFRESH_MIN_MS = 60_000;
/** Internetsiz modda bağlantı yeniden deneme aralığı (ms). */
export const OFFLINE_RECONNECT_MS = 20_000;
