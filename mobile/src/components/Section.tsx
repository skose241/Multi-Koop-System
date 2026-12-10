import type { ReactNode } from 'react';
import { StyleSheet, View } from 'react-native';
import { Text } from 'react-native-paper';

/** Etiket + değer satırı; dar ekranda ve büyük yazıda değer alta geçebilir (taşma olmaz). */
export function Row({
  label,
  children,
  strong,
}: {
  label: string;
  children: ReactNode;
  strong?: boolean;
}) {
  return (
    <View
      style={styles.row}
      accessible
      accessibilityLabel={typeof children === 'string' ? `${label}: ${children}` : undefined}
    >
      <Text variant="bodyLarge" style={styles.label}>
        {label}
      </Text>
      {typeof children === 'string' ? (
        <Text variant="bodyLarge" style={[styles.value, strong && styles.strong]}>
          {children}
        </Text>
      ) : (
        children
      )}
    </View>
  );
}

export function Heading({ children }: { children: string }) {
  return (
    <Text variant="titleLarge" accessibilityRole="header" style={styles.heading}>
      {children}
    </Text>
  );
}

const styles = StyleSheet.create({
  row: { flexDirection: 'row', flexWrap: 'wrap', justifyContent: 'space-between', gap: 4 },
  label: { flexShrink: 1 },
  value: { flexShrink: 1, textAlign: 'right' },
  strong: { fontWeight: '700' },
  heading: { marginTop: 8 },
});
