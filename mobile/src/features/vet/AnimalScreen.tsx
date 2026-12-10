import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { Text } from 'react-native-paper';
import { useGetMyAnimal } from '../../api/generated/endpoints/veteriner/veteriner';
import { useAuth } from '../../auth/AuthContext';
import { InfoCard } from '../../components/InfoCard';
import { QueryBoundary } from '../../components/QueryBoundary';
import { Heading, Row } from '../../components/Section';
import { Screen } from '../../components/Screen';
import { Tag } from '../../components/Tag';
import { formatQuantity } from '../../lib/format';
import { animalStatusLabel, sexLabel, speciesLabel, vetUnitLabel } from '../../lib/labels';
import { formatTurkeyDate, formatTurkeyDateTime } from '../../lib/turkeyTime';
import type { AppStackParamList } from '../../navigation/types';
import { VetFeeNote } from './VetFeeNote';
import { VetRecordCard } from './VetRecordCard';

type Props = NativeStackScreenProps<AppStackParamList, 'Animal'>;

export default function AnimalScreen({ route }: Props) {
  const { hasPermission } = useAuth();
  const showAmounts = hasPermission('Vet.Records.View.Own');
  const query = useGetMyAnimal(route.params.id);
  return (
    <Screen onRefresh={() => query.refetch()}>
      <QueryBoundary query={{ ...query, data: query.data?.data }}>
        {({ animal, records, previousHistory }) => (
          <>
            <InfoCard title={`Küpe no: ${animal.earTag}`}>
              <Tag tone={animal.status === 'Active' ? 'good' : 'neutral'}>
                {animalStatusLabel(animal.status)}
              </Tag>
              {animal.name && <Row label="Ad">{animal.name}</Row>}
              <Row label="Tür">{speciesLabel(animal.species)}</Row>
              {animal.breed && <Row label="Irk">{animal.breed}</Row>}
              <Row label="Cinsiyet">{sexLabel(animal.sex)}</Row>
              <Row label="Doğum tarihi">{formatTurkeyDate(animal.birthDate)}</Row>
            </InfoCard>
            <VetFeeNote />
            <Heading>İşlem geçmişi</Heading>
            {records.length === 0 ? (
              <Text variant="bodyLarge">Bu hayvan için işlem yok.</Text>
            ) : (
              records.map((r) => (
                <VetRecordCard
                  key={r.id}
                  record={r}
                  showAnimals={false}
                  showAmounts={showAmounts}
                />
              ))
            )}
            {previousHistory.length > 0 && (
              <>
                <Heading>Önceki sahiplik dönemi</Heading>
                <Text variant="bodyMedium">
                  Bu hayvan size geçmeden önce yapılan tedaviler. Tutar ve ödeme bilgisi
                  gösterilmez.
                </Text>
                {previousHistory.map((r, i) => (
                  <InfoCard
                    key={`${i}-${r.performedAt}`}
                    title={formatTurkeyDateTime(r.performedAt)}
                  >
                    <Tag>Önceki sahiplik dönemi</Tag>
                    <Text variant="titleMedium">{r.description ?? '-'}</Text>
                    {r.medicines.length > 0 && (
                      <Text variant="bodyMedium">
                        {`İlaçlar: ${r.medicines
                          .map(
                            (m) =>
                              `${m.name} (${formatQuantity(m.quantity)} ${vetUnitLabel(m.unit)})`,
                          )
                          .join(', ')}`}
                      </Text>
                    )}
                  </InfoCard>
                ))}
              </>
            )}
          </>
        )}
      </QueryBoundary>
    </Screen>
  );
}
