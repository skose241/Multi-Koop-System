import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { Text } from 'react-native-paper';
import { useGetMilkRecord } from '../../api/generated/endpoints/süt-takip/süt-takip';
import { InfoCard } from '../../components/InfoCard';
import { QueryBoundary } from '../../components/QueryBoundary';
import { Row } from '../../components/Section';
import { Screen } from '../../components/Screen';
import { Tag } from '../../components/Tag';
import { formatKg, formatMoney, formatUnitPrice } from '../../lib/format';
import { sessionLabel, sourceLabel } from '../../lib/labels';
import { formatTurkeyDate, formatTurkeyDateTime } from '../../lib/turkeyTime';
import type { AppStackParamList } from '../../navigation/types';

type Props = NativeStackScreenProps<AppStackParamList, 'MilkRecord'>;

/** Süt kaydı ayrıntısı: okunan/düzeltilmiş değer ve düzeltme geçmişi. Gerekçe çiftçiye gelmez (null). */
export default function MilkRecordScreen({ route }: Props) {
  const query = useGetMilkRecord(route.params.id);
  return (
    <Screen onRefresh={() => query.refetch()}>
      <QueryBoundary query={{ ...query, data: query.data?.data }}>
        {({ record, corrections, unitPrice, amount }) => {
          const corrected = record.correctedKg !== null;
          return (
            <>
              <InfoCard
                title={`${formatTurkeyDate(record.collectionDate)} · ${sessionLabel(record.session)}`}
              >
                <Text variant="headlineSmall" style={{ fontWeight: '700' }}>
                  {formatKg(record.kg)}
                </Text>
                {corrected && <Tag tone="warn">Düzeltilmiş kayıt</Tag>}
                <Row label="Okunan değer">{formatKg(record.readKg)}</Row>
                {corrected && <Row label="Düzeltilmiş değer">{formatKg(record.correctedKg)}</Row>}
                <Row label="Kaynak">{sourceLabel(record.source)}</Row>
                <Row label="Kaydı giren">{record.collectorName ?? '-'}</Row>
                <Row label="Sisteme girildi">{formatTurkeyDateTime(record.createdAt)}</Row>
                {unitPrice !== null && <Row label="Birim fiyat">{formatUnitPrice(unitPrice)}</Row>}
                {amount !== null && <Row label="Tutar">{formatMoney(amount)}</Row>}
              </InfoCard>
              <InfoCard title="Düzeltme geçmişi">
                {corrections.length === 0 ? (
                  <Text variant="bodyLarge">Bu kayıt düzeltilmemiş.</Text>
                ) : (
                  corrections.map((c) => (
                    <InfoCard key={String(c.revision)}>
                      <Text variant="bodyLarge" style={{ fontWeight: '700' }}>
                        {`${formatKg(c.oldKg)} → ${formatKg(c.newKg)}`}
                      </Text>
                      <Text variant="bodyMedium">{formatTurkeyDateTime(c.correctedAt)}</Text>
                      <Text variant="bodyMedium">{`Düzelten: ${c.correctedByName}`}</Text>
                      {c.reason !== null && (
                        <Text variant="bodyMedium">{`Gerekçe: ${c.reason}`}</Text>
                      )}
                    </InfoCard>
                  ))
                )}
              </InfoCard>
            </>
          );
        }}
      </QueryBoundary>
    </Screen>
  );
}
