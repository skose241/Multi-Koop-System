import { useState, type ReactElement, type ReactNode } from 'react';
import { FlatList, RefreshControl, StyleSheet, View } from 'react-native';
import { Text } from 'react-native-paper';
import { SafeAreaView } from 'react-native-safe-area-context';
import { BigButton } from './BigButton';
import { ErrorBox, Loading, StaleBanner, type QueryLike } from './QueryBoundary';

export interface InfiniteLike extends QueryLike {
  fetchNextPage: () => Promise<unknown>;
  hasNextPage: boolean;
  isFetchingNextPage: boolean;
  isFetchNextPageError: boolean;
  isRefetching: boolean;
}

interface Props<T> {
  query: InfiniteLike;
  items: T[];
  keyExtractor: (item: T) => string;
  renderItem: (item: T) => ReactElement;
  header?: ReactNode;
  emptyText: string;
  /** Başlık altına her zaman eklenen (liste boş olsa da) not. */
  footerNote?: ReactNode;
  /** Aşağı çekince çalışır (verilmezse yalnızca bu liste yenilenir); ekran başka sorguları da yenileyebilir. */
  onRefresh?: () => Promise<unknown>;
}

/** Sonsuz kaydırmalı liste: yükleniyor / boş / hata+tekrar dene / aşağı çek yenile / önceki veri + uyarı. */
export function InfiniteList<T>({
  query,
  items,
  keyExtractor,
  renderItem,
  header,
  emptyText,
  footerNote,
  onRefresh,
}: Props<T>) {
  const [refreshing, setRefreshing] = useState(false);
  const noData = query.data === undefined;
  return (
    <SafeAreaView style={styles.safe} edges={['bottom', 'left', 'right']}>
      <FlatList
        testID="infinite-list"
        data={items}
        keyExtractor={keyExtractor}
        renderItem={({ item }) => renderItem(item)}
        contentContainerStyle={styles.content}
        ItemSeparatorComponent={Gap}
        keyboardShouldPersistTaps="handled"
        refreshControl={
          <RefreshControl
            refreshing={refreshing}
            onRefresh={() => {
              setRefreshing(true);
              void (onRefresh ? onRefresh() : query.refetch()).finally(() => setRefreshing(false));
            }}
          />
        }
        onEndReachedThreshold={0.5}
        onEndReached={() => {
          // Yenileme sürerken sonraki sayfa istenmez (sayfalar kayabilir).
          if (
            query.hasNextPage &&
            !query.isFetchingNextPage &&
            !query.isFetchNextPageError &&
            !query.isRefetching &&
            !refreshing
          ) {
            void query.fetchNextPage();
          }
        }}
        ListHeaderComponent={
          <View style={styles.header}>
            {header}
            <StaleBanner query={query} />
          </View>
        }
        ListEmptyComponent={
          noData ? (
            query.isError ? (
              <ErrorBox error={query.error} onRetry={() => void query.refetch()} />
            ) : (
              <Loading />
            )
          ) : (
            <Text variant="bodyLarge" style={styles.empty}>
              {emptyText}
            </Text>
          )
        }
        ListFooterComponent={
          <View style={styles.footer}>
            {query.isFetchingNextPage && <Loading label="Daha fazlası yükleniyor" />}
            {query.isFetchNextPageError && (
              <BigButton mode="outlined" onPress={() => void query.fetchNextPage()}>
                Daha fazlası yüklenemedi, tekrar dene
              </BigButton>
            )}
            {footerNote}
          </View>
        }
      />
    </SafeAreaView>
  );
}

const Gap = () => <View style={styles.gap} />;

const styles = StyleSheet.create({
  safe: { flex: 1 },
  content: { padding: 20, flexGrow: 1 },
  header: { gap: 12, marginBottom: 12 },
  gap: { height: 12 },
  empty: { paddingVertical: 16 },
  footer: { gap: 12, marginTop: 12 },
});
