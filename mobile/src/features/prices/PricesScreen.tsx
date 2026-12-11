import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { Text } from 'react-native-paper';
import { useListPriceItems } from '../../api/generated/endpoints/fiyatlar/fiyatlar';
import { InfoCard } from '../../components/InfoCard';
import { QueryBoundary } from '../../components/QueryBoundary';
import { Screen } from '../../components/Screen';
import { formatUnitPrice } from '../../lib/format';
import { ledgerUnitLabel, moduleLabel } from '../../lib/labels';
import { formatTurkeyDate } from '../../lib/turkeyTime';
import type { AppStackParamList } from '../../navigation/types';

type Props = NativeStackScreenProps<AppStackParamList, 'Prices'>;

/** Fiyat kalemleri: güncel fiyat ve (varsa) gelecek fiyat + tarihi. Herkes görür. */
export default function PricesScreen({ navigation }: Props) {
  const query = useListPriceItems();
  return (
    <Screen onRefresh={() => query.refetch()}>
      <QueryBoundary
        query={{ ...query, data: query.data?.data }}
        isEmpty={(items) => items.length === 0}
        empty="Fiyat kalemi yok."
      >
        {(items) =>
          items.map((i) => (
            <InfoCard
              key={i.id}
              title={i.name}
              onPress={() => navigation.navigate('PriceHistory', { id: i.id, name: i.name })}
              accessibilityLabel={[
                i.name,
                i.currentPrice !== null
                  ? `Güncel fiyat ${formatUnitPrice(i.currentPrice)} / ${ledgerUnitLabel(i.unit)}, ${formatTurkeyDate(i.currentValidFrom)} tarihinden beri`
                  : 'Güncel fiyat girilmemiş',
                i.nextPrice !== null &&
                  `Gelecek fiyat ${formatUnitPrice(i.nextPrice)} / ${ledgerUnitLabel(i.unit)}, ${formatTurkeyDate(i.nextValidFrom)} tarihinden itibaren`,
                'Fiyat geçmişi için dokunun',
              ]
                .filter(Boolean)
                .join('. ')}
            >
              <Text variant="bodyMedium">{`${moduleLabel(i.module)} · birim: ${ledgerUnitLabel(i.unit)}`}</Text>
              {i.currentPrice !== null ? (
                <>
                  <Text variant="headlineSmall" style={{ fontWeight: '700' }}>
                    {`${formatUnitPrice(i.currentPrice)} / ${ledgerUnitLabel(i.unit)}`}
                  </Text>
                  <Text variant="bodyMedium">
                    {`${formatTurkeyDate(i.currentValidFrom)} tarihinden beri`}
                  </Text>
                </>
              ) : (
                <Text variant="bodyLarge">Güncel fiyat girilmemiş.</Text>
              )}
              {i.nextPrice !== null && (
                <Text variant="bodyLarge">
                  {`Gelecek fiyat: ${formatUnitPrice(i.nextPrice)} / ${ledgerUnitLabel(i.unit)} (${formatTurkeyDate(i.nextValidFrom)} tarihinden itibaren)`}
                </Text>
              )}
            </InfoCard>
          ))
        }
      </QueryBoundary>
    </Screen>
  );
}
