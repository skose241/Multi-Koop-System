import type { ReactNode } from 'react';
import { ActivityIndicator, StyleSheet, View } from 'react-native';
import { Text } from 'react-native-paper';
import { describeError } from '../lib/errorMessages';
import { formatTurkeyTime } from '../lib/turkeyTime';
import { BigButton } from './BigButton';
import { Notice } from './Notice';

/** Hem `useQuery` hem `useInfiniteQuery` sonuçlarının ortak, ekranın ihtiyaç duyduğu kısmı. */
export interface QueryLike {
  data: unknown;
  isPending: boolean;
  isError: boolean;
  error: unknown;
  dataUpdatedAt: number;
  refetch: () => Promise<unknown>;
}

/** Yüklenemedi kutusu + tekrar dene. */
export function ErrorBox({ error, onRetry }: { error: unknown; onRetry: () => void }) {
  return (
    <View style={styles.box}>
      <Notice kind="error">{describeError(error, 'Yüklenemedi.')}</Notice>
      <BigButton mode="outlined" onPress={onRetry}>
        Tekrar dene
      </BigButton>
    </View>
  );
}

export function Loading({ label = 'Yükleniyor' }: { label?: string }) {
  return (
    <View style={styles.loading}>
      <ActivityIndicator size="large" accessibilityLabel={label} />
    </View>
  );
}

/**
 * Yenileme başarısız oldu ama ekranda önceden yüklenmiş veri var: veri kalır, "son güncelleme" saatiyle uyarı verilir.
 */
export function StaleBanner({ query }: { query: QueryLike }) {
  if (!query.isError || query.data === undefined) return null;
  return (
    <View style={styles.box}>
      <Notice kind="error">
        {`Güncellenemedi: ${describeError(query.error, 'Yüklenemedi.')} Son güncelleme: ${formatTurkeyTime(query.dataUpdatedAt)}`}
      </Notice>
      <BigButton mode="outlined" onPress={() => void query.refetch()}>
        Tekrar dene
      </BigButton>
    </View>
  );
}

/**
 * Bir sorgunun yüklenme / hata / veri durumlarını yönetir. Veri varken hata gelirse veri ekranda kalır (StaleBanner).
 * `isEmpty` doğruysa `empty` metni gösterilir.
 */
export function QueryBoundary<T>({
  query,
  children,
  isEmpty,
  empty,
}: {
  query: QueryLike & { data: T | undefined };
  children: (data: T) => ReactNode;
  isEmpty?: (data: T) => boolean;
  empty?: string;
}) {
  if (query.data === undefined) {
    if (query.isError) return <ErrorBox error={query.error} onRetry={() => void query.refetch()} />;
    return <Loading />;
  }
  return (
    <>
      <StaleBanner query={query} />
      {isEmpty?.(query.data) ? (
        <Text variant="bodyLarge" style={styles.empty}>
          {empty ?? 'Kayıt yok'}
        </Text>
      ) : (
        children(query.data)
      )}
    </>
  );
}

const styles = StyleSheet.create({
  box: { gap: 8 },
  loading: { paddingVertical: 24, alignItems: 'center' },
  empty: { paddingVertical: 16 },
});
