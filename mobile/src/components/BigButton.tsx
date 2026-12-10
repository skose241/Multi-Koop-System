import { Button, type ButtonProps } from 'react-native-paper';
import { StyleSheet } from 'react-native';
import { TOUCH_TARGET } from '../theme/theme';

/** Büyük dokunma alanlı düğme. `loading` iken devre dışıdır (çift gönderim engeli). */
export function BigButton({ loading, disabled, ...rest }: ButtonProps) {
  return (
    <Button
      mode="contained"
      {...rest}
      loading={loading}
      disabled={disabled || loading}
      contentStyle={[styles.content, rest.contentStyle]}
      labelStyle={[styles.label, rest.labelStyle]}
      accessibilityLabel={
        rest.accessibilityLabel ?? (typeof rest.children === 'string' ? rest.children : undefined)
      }
    />
  );
}

export function LinkButton(props: ButtonProps) {
  return <BigButton mode="text" {...props} />;
}

const styles = StyleSheet.create({
  content: { minHeight: TOUCH_TARGET },
  label: { fontSize: 18 },
});
