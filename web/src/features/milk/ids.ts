/** Form açılışında üretilen istemci UUID'si (idempotent gönderim anahtarı). */
export function newClientId(): string {
  return crypto.randomUUID();
}
