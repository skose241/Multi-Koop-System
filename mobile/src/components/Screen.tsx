import { useEffect, useRef, type ComponentRef, type ReactNode } from 'react';
import { ScrollView, StyleSheet } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { useTheme } from 'react-native-paper';

/**
 * Klavye açıkken içerik kaydırılabilir kalır; dokunuşlar odak kaybettirmeden butonlara ulaşır.
 * `scrollToTopKey` her değiştiğinde (yeni mesaj) ekran en üste kayar; mesajlar ekranın üstündedir.
 */
export function Screen({
  children,
  scrollToTopKey,
}: {
  children: ReactNode;
  scrollToTopKey?: number;
}) {
  const theme = useTheme();
  const ref = useRef<ComponentRef<typeof ScrollView>>(null);
  useEffect(() => {
    if (scrollToTopKey) ref.current?.scrollTo({ y: 0, animated: true });
  }, [scrollToTopKey]);
  return (
    <SafeAreaView style={[styles.safe, { backgroundColor: theme.colors.background }]}>
      <ScrollView
        ref={ref}
        contentContainerStyle={styles.content}
        keyboardShouldPersistTaps="handled"
        keyboardDismissMode="on-drag"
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
