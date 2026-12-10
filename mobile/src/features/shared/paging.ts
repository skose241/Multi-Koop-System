/** Sayfalı yanıtlar için sonraki sayfa numarası (yüklenen kayıt sayısı toplamdan azsa). */
export function nextPageParam(
  last: { items: unknown[]; totalCount: number | string },
  all: { items: unknown[] }[],
): number | undefined {
  const loaded = all.reduce((n, p) => n + p.items.length, 0);
  return last.items.length > 0 && loaded < Number(last.totalCount) ? all.length + 1 : undefined;
}

export const PAGE_SIZE = 20;

/**
 * Sayfaları birleştirir ve aynı kimlikli kayıtları tek yapar (ilk görülen kalır). Sayfalar yüklenirken yeni kayıt
 * eklenirse offset sayfalama bir kaydı iki sayfada da getirebilir; ekranda iki kez görünmemelidir.
 */
export function mergePages<T>(pages: { items: T[] }[] | undefined, key: (item: T) => string): T[] {
  const seen = new Set<string>();
  const out: T[] = [];
  for (const page of pages ?? []) {
    for (const item of page.items) {
      const k = key(item);
      if (seen.has(k)) continue;
      seen.add(k);
      out.push(item);
    }
  }
  return out;
}
