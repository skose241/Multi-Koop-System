import { StyleSheet, View } from 'react-native';
import { Text, useTheme } from 'react-native-paper';

/** Ekran okuyucuya otomatik okunan bilgi/hata kutusu. */
export function Notice({ kind, children }: { kind: 'error' | 'info'; children: string }) {
  const theme = useTheme();
  const isError = kind === 'error';
  return (
    <View
      accessibilityRole={isError ? 'alert' : undefined}
      accessibilityLiveRegion="polite"
      style={[
        styles.box,
        {
          backgroundColor: isError ? theme.colors.errorContainer : theme.colors.secondaryContainer,
        },
      ]}
    >
      <Text
        variant="bodyLarge"
        style={{
          color: isError ? theme.colors.onErrorContainer : theme.colors.onSecondaryContainer,
        }}
      >
        {children}
      </Text>
    </View>
  );
}

const styles = StyleSheet.create({ box: { padding: 14, borderRadius: 12 } });
