import { useState } from 'react';
import { StyleSheet, View } from 'react-native';
import { HelperText, Text, TextInput } from 'react-native-paper';
import { useListHouseholds } from '../../api/generated/endpoints/haneler/haneler';
import { BigButton } from '../../components/BigButton';
import { InfoCard } from '../../components/InfoCard';
import { describeError } from '../../lib/errorMessages';
import { useDebounced } from '../../lib/useDebounced';

export interface HouseholdChoice {
  id: string;
  memberNo: string;
  name: string;
}

const MIN_SEARCH = 2;

/** Üye no ya da ada göre aktif hane arama (en az 2 karakter); seçilince seçilen hane gösterilir. */
export function HouseholdPicker({
  value,
  onChange,
  error,
}: {
  value: HouseholdChoice | null;
  onChange: (choice: HouseholdChoice | null) => void;
  error?: string;
}) {
  const [text, setText] = useState('');
  const search = useDebounced(text.trim());
  const enabled = search.length >= MIN_SEARCH && value === null;
  const query = useListHouseholds(
    { search, status: 'Active', pageSize: 20 },
    { query: { enabled } },
  );

  if (value) {
    return (
      <InfoCard
        title="Hane"
        accessibilityLabel={`Seçilen hane: ${value.name}, üye no ${value.memberNo}`}
        footer={
          <BigButton
            mode="outlined"
            onPress={() => {
              setText('');
              onChange(null);
            }}
          >
            Haneyi değiştir
          </BigButton>
        }
      >
        <Text variant="titleMedium">{value.name}</Text>
        <Text variant="bodyLarge">{`Üye no: ${value.memberNo}`}</Text>
      </InfoCard>
    );
  }

  const items = query.data?.data.items ?? [];
  const waiting = text.trim() !== search; // yazmaya devam ediliyor
  return (
    <View style={styles.gap}>
      <TextInput
        mode="outlined"
        label="Hane ara (üye no ya da ad)"
        accessibilityLabel="Hane ara"
        value={text}
        onChangeText={setText}
        autoCorrect={false}
        error={!!error}
        style={styles.input}
      />
      <HelperText type="error" visible={!!error} style={styles.helper}>
        {error ?? ''}
      </HelperText>
      {text.trim().length > 0 && text.trim().length < MIN_SEARCH && (
        <Text variant="bodyMedium">Aramak için en az 2 karakter yazın.</Text>
      )}
      {enabled && query.isError && (
        <Text variant="bodyLarge">{`Hane aranamadı: ${describeError(query.error)}`}</Text>
      )}
      {enabled && !waiting && query.data !== undefined && items.length === 0 && (
        <Text variant="bodyLarge">Aktif hane bulunamadı.</Text>
      )}
      {enabled &&
        !waiting &&
        items.map((h) => (
          <InfoCard
            key={h.id}
            onPress={() => onChange({ id: h.id, memberNo: h.memberNo, name: h.displayName })}
            accessibilityLabel={`Seç: ${h.displayName}, üye no ${h.memberNo}`}
          >
            <Text variant="titleMedium">{h.displayName}</Text>
            <Text variant="bodyLarge">{`Üye no: ${h.memberNo}`}</Text>
          </InfoCard>
        ))}
    </View>
  );
}

const styles = StyleSheet.create({
  gap: { gap: 8 },
  input: { fontSize: 20 },
  helper: { fontSize: 15 },
});
