import { useState } from 'react';
import { Controller, type Control, type FieldPath, type FieldValues } from 'react-hook-form';
import { StyleSheet, View } from 'react-native';
import { HelperText, TextInput } from 'react-native-paper';
import type { Ref } from 'react';

/** Alanı odaklamak için yeterli en küçük arayüz (Paper TextInput tutamacı ile uyumlu). */
export interface FieldHandle {
  focus: () => void;
}

interface Props<T extends FieldValues> {
  control: Control<T>;
  name: FieldPath<T>;
  label: string;
  /** Yalnızca rakam kabul edilir; yapıştırılan boşluk/harf atılır. */
  digitsOnly?: boolean;
  maxLength?: number;
  /** Birden çok satırlı alan (not, açıklama). */
  multiline?: boolean;
  /** PIN gibi gizli alanlar: göster/gizle düğmesi ile. */
  secret?: boolean;
  keyboardType?: 'number-pad' | 'decimal-pad' | 'phone-pad' | 'default';
  autoComplete?: 'off' | 'tel' | 'sms-otp';
  returnKeyType?: 'next' | 'done';
  onSubmitEditing?: () => void;
  inputRef?: Ref<FieldHandle>;
  /** Testlerde alanı bulmak için. */
  testID?: string;
}

export function FormTextField<T extends FieldValues>({
  control,
  name,
  label,
  digitsOnly,
  maxLength,
  multiline,
  secret,
  keyboardType = 'default',
  autoComplete = 'off',
  returnKeyType,
  onSubmitEditing,
  inputRef,
  testID,
}: Props<T>) {
  const [visible, setVisible] = useState(false);
  return (
    <Controller
      control={control}
      name={name}
      render={({ field, fieldState }) => (
        <View style={styles.wrap}>
          <TextInput
            ref={inputRef as Ref<never>}
            testID={testID}
            mode="outlined"
            label={label}
            accessibilityLabel={label}
            value={(field.value as string | undefined) ?? ''}
            onChangeText={(t) => field.onChange(digitsOnly ? t.replace(/\D/g, '') : t)}
            onBlur={field.onBlur}
            error={!!fieldState.error}
            maxLength={maxLength}
            multiline={multiline}
            keyboardType={keyboardType}
            inputMode={
              keyboardType === 'default'
                ? undefined
                : keyboardType === 'phone-pad'
                  ? 'tel'
                  : keyboardType === 'decimal-pad'
                    ? 'decimal'
                    : 'numeric'
            }
            autoComplete={autoComplete}
            importantForAutofill={autoComplete === 'off' ? 'no' : 'yes'}
            autoCapitalize="none"
            autoCorrect={false}
            secureTextEntry={secret && !visible}
            returnKeyType={returnKeyType}
            onSubmitEditing={onSubmitEditing}
            style={styles.input}
            right={
              secret ? (
                <TextInput.Icon
                  icon={visible ? 'eye-off' : 'eye'}
                  onPress={() => setVisible((v) => !v)}
                  accessibilityLabel={visible ? "PIN'i gizle" : "PIN'i göster"}
                />
              ) : undefined
            }
          />
          <HelperText type="error" visible={!!fieldState.error} style={styles.helper}>
            {fieldState.error?.message ?? ''}
          </HelperText>
        </View>
      )}
    />
  );
}

const styles = StyleSheet.create({
  wrap: { marginBottom: 2 },
  input: { fontSize: 20 },
  helper: { fontSize: 15 },
});
