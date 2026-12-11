import { StyleSheet, View } from 'react-native';
import { Text, useTheme } from 'react-native-paper';

/** Küçük etiket (ör. "Düzeltildi"). Anlam yazıdadır; renk yalnızca destekleyicidir. */
export function Tag({
  children,
  tone = 'neutral',
}: {
  children: string;
  tone?: 'neutral' | 'warn' | 'good' | 'bad';
}) {
  const theme = useTheme();
  const colors = {
    neutral: [theme.colors.surfaceVariant, theme.colors.onSurfaceVariant],
    warn: ['#FFE9B3', '#5A3C00'],
    good: ['#D7F0DA', '#0D4A14'],
    bad: ['#FAD4D4', '#7A0F0F'],
  }[tone] as [string, string];
  return (
    <View style={[styles.tag, { backgroundColor: colors[0] }]}>
      <Text variant="labelLarge" style={[styles.text, { color: colors[1] }]}>
        {children}
      </Text>
    </View>
  );
}

const styles = StyleSheet.create({
  tag: { borderRadius: 8, paddingHorizontal: 10, paddingVertical: 4, alignSelf: 'flex-start' },
  text: { fontSize: 15 },
});
