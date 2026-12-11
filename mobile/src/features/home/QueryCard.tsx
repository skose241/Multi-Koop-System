import type { ReactNode } from 'react';
import { StyleSheet, View } from 'react-native';
import { ActivityIndicator, Text } from 'react-native-paper';
import { BigButton } from '../../components/BigButton';
import { InfoCard } from '../../components/InfoCard';
import type { QueryLike } from '../../components/QueryBoundary';
import { describeError } from '../../lib/errorMessages';
import { formatTurkeyTime } from '../../lib/turkeyTime';

/**
 * Ana sayfa kartı: kendi yüklenme/hata durumunu yönetir; biri düşerse diğer kartlar etkilenmez.
 * Veri varken yenileme hatası olursa veri kalır, "son güncelleme" saati gösterilir.
 * Kart yüklenirken ve hatada da dokunulabilir: zayıf ağda dokunuş karşılıksız kalmaz.
 */
export function QueryCard<T>({
  title,
  titleFor,
  query,
  onPress,
  accessibilityLabel,
  hide,
  children,
}: {
  title: string;
  /** Veri geldikten sonra başlık verinin durumuna göre değişebilir (yüklenirken `title` kullanılır). */
  titleFor?: (data: T) => string;
  query: QueryLike & { data: T | undefined };
  onPress: () => void;
  accessibilityLabel: (data: T) => string;
  /** Veri geldikten sonra kartı gizler (ör. yaklaşan kontrol yoksa). */
  hide?: (data: T) => boolean;
  children: (data: T) => ReactNode;
}) {
  if (query.data === undefined) {
    if (query.isError) {
      return (
        <InfoCard
          title={title}
          onPress={onPress}
          accessibilityLabel={`${title}. Yüklenemedi. Açmak için dokunun`}
          footer={
            <BigButton mode="outlined" onPress={() => void query.refetch()}>
              Tekrar dene
            </BigButton>
          }
        >
          <Text variant="bodyLarge">{`Yüklenemedi: ${describeError(query.error, 'Bir sorun oluştu.')}`}</Text>
        </InfoCard>
      );
    }
    return (
      <InfoCard
        title={title}
        onPress={onPress}
        accessibilityLabel={`${title}. Yükleniyor. Açmak için dokunun`}
      >
        <View style={styles.loading}>
          <ActivityIndicator />
          <Text variant="bodyLarge">Yükleniyor…</Text>
        </View>
      </InfoCard>
    );
  }
  if (hide?.(query.data)) return null;
  const stale = query.isError;
  const shownTitle = titleFor?.(query.data) ?? title;
  return (
    <InfoCard
      title={shownTitle}
      onPress={onPress}
      accessibilityLabel={`${shownTitle}. ${accessibilityLabel(query.data)}${stale ? '. Güncellenemedi' : ''}. Açmak için dokunun`}
    >
      {children(query.data)}
      {stale && (
        <Text variant="bodyMedium" style={styles.stale}>
          {`Güncellenemedi (bağlantı sorunu). Son güncelleme: ${formatTurkeyTime(query.dataUpdatedAt)}`}
        </Text>
      )}
    </InfoCard>
  );
}

const styles = StyleSheet.create({
  loading: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  stale: { color: '#8A5A00' },
});
