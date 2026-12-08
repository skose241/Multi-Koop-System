/** Access token yalnızca bellekte tutulur (localStorage/sessionStorage kullanılmaz). */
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
