import { fireEvent, render, screen } from '@testing-library/react-native';
import { Text } from 'react-native';
import { InfiniteList, type InfiniteLike } from './InfiniteList';

const query = (over: Partial<InfiniteLike> = {}): InfiniteLike => ({
  data: [1],
  error: null,
  isPending: false,
  isError: false,
  isRefetching: false,
  dataUpdatedAt: Date.now(),
  refetch: jest.fn(async () => undefined),
  fetchNextPage: jest.fn(async () => undefined),
  hasNextPage: true,
  isFetchingNextPage: false,
  isFetchNextPageError: false,
  ...over,
});

async function renderList(q: InfiniteLike) {
  return render(
    <InfiniteList
      query={q}
      items={['a']}
      keyExtractor={(x) => x}
      renderItem={(x) => <Text>{x}</Text>}
      emptyText="boş"
    />,
  );
}

describe('InfiniteList: sonraki sayfa', () => {
  it('liste sonuna gelince sonraki sayfayı ister', async () => {
    const q = query();
    await renderList(q);
    fireEvent(screen.getByTestId('infinite-list'), 'endReached');
    expect(q.fetchNextPage).toHaveBeenCalledTimes(1);
  });

  it('yenileme sürerken sonraki sayfa istenmez', async () => {
    const q = query({ isRefetching: true });
    await renderList(q);
    fireEvent(screen.getByTestId('infinite-list'), 'endReached');
    expect(q.fetchNextPage).not.toHaveBeenCalled();
  });

  it.each([
    ['sayfa zaten yükleniyor', { isFetchingNextPage: true }],
    ['sayfa hatası var', { isFetchNextPageError: true }],
    ['sonraki sayfa yok', { hasNextPage: false }],
  ])('%s: istenmez', async (_name, over) => {
    const q = query(over);
    await renderList(q);
    fireEvent(screen.getByTestId('infinite-list'), 'endReached');
    expect(q.fetchNextPage).not.toHaveBeenCalled();
  });
});
