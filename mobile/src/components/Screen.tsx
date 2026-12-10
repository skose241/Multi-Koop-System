import { useEffect, useRef, useState, type ComponentRef, type ReactNode } from 'react';
import { RefreshControl, ScrollView, StyleSheet } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { useTheme } from 'react-native-paper';

interface Props {
  children: ReactNode;
  /** Her değiştiğinde (yeni mesaj) ekran en üste kayar; mesajlar ekranın üstündedir. */
  scrollToTopKey?: number;
  /** Verilirse aşağı çekip yenileme açılır. */
  onRefresh?: () => Promise<unknown>;
}

/** Klavye açıkken içerik kaydırılabilir kalır; dokunuşlar odak kaybettirmeden butonlara ulaşır. */
export function Screen({ children, scrollToTopKey, onRefresh }: Props) {
  const theme = useTheme();
  const ref = useRef<ComponentRef<typeof ScrollView>>(null);
  const [refreshing, setRefreshing] = useState(false);
  useEffect(() => {
    if (scrollToTopKey) ref.current?.scrollTo({ y: 0, animated: true });
  }, [scrollToTopKey]);
  return (
    <SafeAreaView style={[styles.safe, { backgroundColor: theme.colors.background }]}>
      <ScrollView
        ref={ref}
        testID="screen-scroll"
        contentContainerStyle={styles.content}
        keyboardShouldPersistTaps="handled"
        keyboardDismissMode="on-drag"
        refreshControl={
          onRefresh ? (
            <RefreshControl
              refreshing={refreshing}
              onRefresh={() => {
                setRefreshing(true);
                void onRefresh().finally(() => setRefreshing(false));
              }}
            />
          ) : undefined
        }
      >
        {children}
      </ScrollView>
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  safe: { flex: 1 },
  content: { flexGrow: 1, padding: 20, gap: 12 },
});
