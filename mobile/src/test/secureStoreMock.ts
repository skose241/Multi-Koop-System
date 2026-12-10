/** expo-secure-store için bellekte çalışan sahte uygulama (testlerde jest.mock ile kullanılır). */
export const secureStoreData = new Map<string, string>();
/** Sıradaki N yazma/okuma çağrısı hata verir (Infinity: hep). */
export const secureStoreFailures = { setItem: 0, getItem: 0 };
/** Dolu ise yazmalar bu söz çözülene kadar bekler (yavaş depo benzetimi). */
export const secureStoreGate: { writes: Promise<void> | null; reads: Promise<void> | null } = {
  writes: null,
  reads: null,
};

export const secureStoreMock = {
  getItemAsync: jest.fn(async (key: string) => {
    if (secureStoreGate.reads) await secureStoreGate.reads;
    if (secureStoreFailures.getItem > 0) {
      secureStoreFailures.getItem -= 1;
      throw new Error('depo okunamadı');
    }
    return secureStoreData.get(key) ?? null;
  }),
  setItemAsync: jest.fn(async (key: string, value: string) => {
    if (secureStoreGate.writes) await secureStoreGate.writes;
    if (secureStoreFailures.setItem > 0) {
      secureStoreFailures.setItem -= 1;
      throw new Error('depo yazılamadı');
    }
    secureStoreData.set(key, value);
  }),
  deleteItemAsync: jest.fn(async (key: string) => {
    secureStoreData.delete(key);
  }),
};
