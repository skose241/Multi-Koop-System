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

/**
 * Sunucunun kimliğini DOĞRULADIĞI (`/api/me` başarılı) kullanıcı ve o andaki oturum sayacı. Telefondaki süt kuyruğu
 * yalnızca bu kullanıcının satırları için ve sayaç değişmediği sürece gönderilir.
 */
export interface VerifiedUser {
  userId: string;
  epoch: number;
}
let verified: VerifiedUser | null = null;
export const verifiedUser = {
  /** Oturum sayacı değiştiyse (çıkış/giriş) doğrulama geçersizdir. */
  get: (): VerifiedUser | null => (verified && verified.epoch === epoch ? verified : null),
  set: (value: VerifiedUser | null) => {
    verified = value;
  },
};
