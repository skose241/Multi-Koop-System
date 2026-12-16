import { sessionEpoch } from '../api/session';
import { newClientId } from '../offline/uuid';

/**
 * Başarıyla SONUÇLANMAMIŞ gönderimlerin istemci kimlikleri (yanıt kaybolmuş olabilir). Yalnızca bellekte tutulur
 * (diske yazılmaz; uygulama kapanırsa kaybolması kabul). Kullanıcı bazındadır ve oturum sayacına bağlıdır:
 * çıkış/giriş olunca eski kayıtlar geçersizdir. Ekrandan çıkıp dönünce de korunur; aynı veri yeniden girilirse
 * AYNI kimlik gider, böylece sunucu ikinci kaydı yazmaz. Kimlik istekten ÖNCE yazılır ve yalnızca başarıda (ya da
 * sunucu "kimlik başka veride kullanılmış" derse) silinir: tekrar denemede gelen bir hata (oturum, istek sınırı, 500)
 * ilk gönderimin kaydedilmediğini göstermez. Hiç yazılmamış kaydın kimliğini yeniden kullanmak zararsızdır.
 */
const store = new Map<string, string>();

const key = (userId: string, scope: string, fingerprint: string) =>
  `${sessionEpoch.get()}|${userId}|${scope}|${fingerprint}`;

export const pendingIds = {
  /** Bu verinin bekleyen kimliği; yoksa yenisi üretilip saklanır. */
  getOrCreate(userId: string, scope: string, fingerprint: string): string {
    const prefix = `${sessionEpoch.get()}|`;
    for (const k of store.keys()) if (!k.startsWith(prefix)) store.delete(k); // eski oturumların kalıntısı
    const k = key(userId, scope, fingerprint);
    const id = store.get(k) ?? newClientId();
    store.set(k, id);
    return id;
  },
  delete(userId: string, scope: string, fingerprint: string): void {
    store.delete(key(userId, scope, fingerprint));
  },
  clear(): void {
    store.clear();
  },
};
