/** Access token yalnızca bellekte tutulur (diske yazılmaz). */
let accessToken: string | null = null;

export const accessTokenStore = {
  get: () => accessToken,
  set: (token: string | null) => {
    accessToken = token;
  },
};

type ExpiredHandler = () => void;
let expiredHandler: ExpiredHandler | null = null;

/** Oturum yenilenemediğinde (401 + refresh başarısız) çağrılacak işleyiciyi kaydeder. */
export function setSessionExpiredHandler(handler: ExpiredHandler | null): void {
  expiredHandler = handler;
}

export function notifySessionExpired(): void {
  expiredHandler?.();
}

/**
 * Oturum sayacı (epoch). Her oturum değişiminde (giriş, çıkış, sunucunun oturumu bitirmesi) artar.
 * Uçuştaki refresh/istekler başlarken sayacı yakalar; sayaç değiştiyse sonuçları artık uygulanmaz
 * (eski oturumun belirteçleri yazılmaz, yeni oturum sonlandırılmaz).
 */
let epoch = 0;
export const sessionEpoch = {
  get: () => epoch,
  bump: () => ++epoch,
};
