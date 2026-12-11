import { mergePages, nextPageParam } from './paging';

describe('sayfalama', () => {
  const page = (n: number) => ({ items: new Array(n).fill(0) });
  it('yüklenen sayı toplamdan azsa sonraki sayfa numarası döner', () => {
    expect(nextPageParam({ items: page(20).items, totalCount: 45 }, [page(20)])).toBe(2);
    expect(nextPageParam({ items: page(20).items, totalCount: '45' }, [page(20), page(20)])).toBe(
      3,
    );
  });
  it('hepsi yüklendiyse ya da sayfa boşsa durur', () => {
    expect(
      nextPageParam({ items: page(5).items, totalCount: 25 }, [page(20), page(5)]),
    ).toBeUndefined();
    expect(nextPageParam({ items: [], totalCount: 100 }, [page(20), page(0)])).toBeUndefined();
  });
});

describe('mergePages', () => {
  const p = (...ids: string[]) => ({ items: ids.map((id) => ({ id })) });
  it('sayfalar arası yinelenen kimlikler tek kez gelir (ilki kalır), sıra korunur', () => {
    const merged = mergePages([p('a', 'b'), p('b', 'c'), p('a')], (x) => x.id);
    expect(merged.map((x) => x.id)).toEqual(['a', 'b', 'c']);
  });
  it('veri yoksa boş', () => {
    expect(mergePages(undefined, (x: { id: string }) => x.id)).toEqual([]);
  });
});
