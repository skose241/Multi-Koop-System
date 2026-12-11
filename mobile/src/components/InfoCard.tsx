import type { ReactNode } from 'react';
import { StyleSheet, View, type StyleProp, type ViewStyle } from 'react-native';
import { Surface, Text, TouchableRipple, useTheme } from 'react-native-paper';

interface Props {
  title?: string;
  children: ReactNode;
  onPress?: () => void;
  /** Ekran okuyucu için kartın tamamını özetleyen etiket (verilmezse içerik okunur). */
  accessibilityLabel?: string;
  style?: StyleProp<ViewStyle>;
  footer?: ReactNode;
}

/** Büyük, kenarlıklı bilgi kartı; `onPress` varsa kartın tamamı dokunulabilir (en az 56 dp). */
export function InfoCard({ title, children, onPress, accessibilityLabel, style, footer }: Props) {
  const theme = useTheme();
  const body = (
    <View style={styles.body}>
      {title && (
        <Text variant="titleMedium" style={{ color: theme.colors.primary }}>
          {title}
        </Text>
      )}
      {children}
    </View>
  );
  return (
    <Surface
      elevation={1}
      style={[styles.card, { borderColor: theme.colors.outlineVariant }, style]}
    >
      <View style={styles.clip}>
        {onPress ? (
          <TouchableRipple
            onPress={onPress}
            accessibilityRole="button"
            accessibilityLabel={accessibilityLabel}
            style={styles.press}
          >
            {body}
          </TouchableRipple>
        ) : (
          <View
            style={styles.press}
            accessible={!!accessibilityLabel}
            accessibilityLabel={accessibilityLabel}
          >
            {body}
          </View>
        )}
        {footer && <View style={styles.footer}>{footer}</View>}
      </View>
    </Surface>
  );
}

const styles = StyleSheet.create({
  card: { borderRadius: 12, borderWidth: 1 },
  clip: { borderRadius: 12, overflow: 'hidden' },
  press: { minHeight: 56 },
  body: { padding: 16, gap: 6 },
  footer: { paddingHorizontal: 16, paddingBottom: 16 },
});
