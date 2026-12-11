import { randomUUID } from 'expo-crypto';

/** Kayıt kimliği (clientId): güvenli rastgele UUID; `Math.random` kullanılmaz. */
export function newClientId(): string {
  return randomUUID();
}
