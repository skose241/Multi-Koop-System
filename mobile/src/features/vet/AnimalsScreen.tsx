import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useInfiniteQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { StyleSheet, View } from 'react-native';
import { Text } from 'react-native-paper';
import {
  getListMyAnimalsQueryKey,
  getListMyVetRecordsQueryKey,
  listMyAnimals,
  listMyVetRecords,
  useListMyUpcomingChecks,
} from '../../api/generated/endpoints/veteriner/veteriner';
import type { AnimalDto, AnimalStatus, MyVetRecordDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { InfiniteList } from '../../components/InfiniteList';
import { InfoCard } from '../../components/InfoCard';
import { QueryBoundary } from '../../components/QueryBoundary';
import { Screen } from '../../components/Screen';
import { Tag } from '../../components/Tag';
import {
  ANIMAL_STATUSES,
  animalStatusLabel,
  checkKindLabel,
  sexLabel,
  speciesLabel,
} from '../../lib/labels';
import { formatTurkeyDate } from '../../lib/turkeyTime';
import type { AnimalsTab, AppStackParamList } from '../../navigation/types';
import { PAGE_SIZE, mergePages, nextPageParam } from '../shared/paging';
import { VetFeeNote } from './VetFeeNote';
import { VetRecordCard } from './VetRecordCard';

type Props = NativeStackScreenProps<AppStackParamList, 'Animals'>;

const PERM_ANIMALS = 'Vet.Animals.View.Own';
const PERM_RECORDS = 'Vet.Records.View.Own';

/** Çiftçi: Hayvanlarım, yaklaşan kontroller ve veteriner işlemlerim (izinlere göre sekmeler). */
export default function AnimalsScreen({ route, navigation }: Props) {
  const { hasPermission } = useAuth();
  const tabs: { key: AnimalsTab; label: string }[] = [
    ...(hasPermission(PERM_ANIMALS) ? [{ key: 'animals' as const, label: 'Hayvanlarım' }] : []),
    ...(hasPermission(PERM_RECORDS)
      ? [
          { key: 'checks' as const, label: 'Yaklaşan kontroller' },
          { key: 'records' as const, label: 'İşlemlerim' },
        ]
      : []),
  ];
  const [requested, setRequested] = useState<AnimalsTab | undefined>(route.params?.tab);
  const active = tabs.find((t) => t.key === requested)?.key ?? tabs[0]?.key;

  const header = (
    <View style={styles.gap}>
      <VetFeeNote />
      <View style={styles.tabs} accessibilityRole="tablist">
        {tabs.map((t) => (
          <BigButton
            key={t.key}
            mode={t.key === active ? 'contained' : 'outlined'}
            style={styles.tab}
            accessibilityState={{ selected: t.key === active }}
            onPress={() => setRequested(t.key)}
          >
            {t.label}
          </BigButton>
        ))}
      </View>
    </View>
  );

  if (!active) {
    return (
      <Screen>
        <Text variant="bodyLarge">Bu bölümü görüntüleme yetkiniz yok.</Text>
      </Screen>
    );
  }
  if (active === 'animals')
    return <AnimalList header={header} onOpen={(id) => navigation.navigate('Animal', { id })} />;
  if (active === 'checks') return <Checks header={header} />;
  return <Records header={header} />;
}

function AnimalList({ header, onOpen }: { header: React.ReactNode; onOpen: (id: string) => void }) {
  const [status, setStatus] = useState<AnimalStatus | undefined>(undefined);
  const base = { pageSize: PAGE_SIZE, ...(status ? { status } : {}) };
  const query = useInfiniteQuery({
    queryKey: [...getListMyAnimalsQueryKey(base), 'infinite'],
    initialPageParam: 1,
    queryFn: async ({ pageParam }) => (await listMyAnimals({ ...base, page: pageParam })).data,
    getNextPageParam: (last, all) => nextPageParam(last, all),
  });
  const items = mergePages(query.data?.pages, (x) => x.id);
  return (
    <InfiniteList<AnimalDto>
      query={query}
      items={items}
      keyExtractor={(a) => a.id}
      emptyText={status ? 'Bu durumda hayvanınız yok.' : 'Kayıtlı hayvanınız yok.'}
      header={
        <View style={styles.gap}>
          {header}
          <View style={styles.tabs} accessibilityRole="radiogroup">
            <BigButton
              mode={status === undefined ? 'contained' : 'outlined'}
              style={styles.chip}
              onPress={() => setStatus(undefined)}
            >
              Hepsi
            </BigButton>
            {ANIMAL_STATUSES.map((s) => (
              <BigButton
                key={s.value}
                mode={status === s.value ? 'contained' : 'outlined'}
                style={styles.chip}
                onPress={() => setStatus(s.value)}
              >
                {s.label}
              </BigButton>
            ))}
          </View>
        </View>
      }
      renderItem={(a) => (
        <InfoCard
          onPress={() => onOpen(a.id)}
          accessibilityLabel={`Küpe no ${a.earTag}, ${speciesLabel(a.species)}${a.name ? `, ${a.name}` : ''}, ${sexLabel(a.sex)}, ${animalStatusLabel(a.status)}. Ayrıntı için dokunun`}
        >
          <Text variant="titleLarge">{`Küpe no: ${a.earTag}`}</Text>
          <Text variant="bodyLarge">
            {`${speciesLabel(a.species)}${a.name ? ` · ${a.name}` : ''} · ${sexLabel(a.sex)}`}
          </Text>
          <Tag tone={a.status === 'Active' ? 'good' : 'neutral'}>{animalStatusLabel(a.status)}</Tag>
        </InfoCard>
      )}
    />
  );
}

const DAY_CHOICES = [30, 60, 90, 180];

function Checks({ header }: { header: React.ReactNode }) {
  const [days, setDays] = useState(60);
  const query = useListMyUpcomingChecks({ days });
  return (
    <Screen onRefresh={() => query.refetch()}>
      {header}
      <View style={styles.tabs}>
        {DAY_CHOICES.map((d) => (
          <BigButton
            key={d}
            mode={d === days ? 'contained' : 'outlined'}
            style={styles.chip}
            onPress={() => setDays(d)}
          >{`${d} gün`}</BigButton>
        ))}
      </View>
      <QueryBoundary
        query={{ ...query, data: query.data?.data }}
        isEmpty={(d) => d.length === 0}
        empty={`Önümüzdeki ${days} günde yaklaşan kontrol yok.`}
      >
        {(checks) =>
          checks.map((c) => (
            <InfoCard key={c.recordId} title={formatTurkeyDate(c.checkDate)}>
              <Text variant="titleMedium">{checkKindLabel(c.checkKind)}</Text>
              <Text variant="bodyMedium">
                {c.animals.length > 0
                  ? `Hayvan: ${c.animals.map((a) => a.earTag).join(', ')}`
                  : 'Hayvan bilgisi yok'}
              </Text>
              <Text variant="bodyMedium">{`Veteriner: ${c.veterinarianName}`}</Text>
            </InfoCard>
          ))
        }
      </QueryBoundary>
    </Screen>
  );
}

function Records({ header }: { header: React.ReactNode }) {
  const base = { pageSize: PAGE_SIZE };
  const query = useInfiniteQuery({
    queryKey: [...getListMyVetRecordsQueryKey(base), 'infinite'],
    initialPageParam: 1,
    queryFn: async ({ pageParam }) => (await listMyVetRecords({ ...base, page: pageParam })).data,
    getNextPageParam: (last, all) => nextPageParam(last, all),
  });
  const items = mergePages(query.data?.pages, (x) => x.id);
  return (
    <InfiniteList<MyVetRecordDto>
      query={query}
      items={items}
      keyExtractor={(r) => r.id}
      emptyText="Veteriner işlemi yok."
      header={header}
      renderItem={(r) => <VetRecordCard record={r} />}
    />
  );
}

const styles = StyleSheet.create({
  gap: { gap: 12 },
  tabs: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  tab: { flexGrow: 1 },
  chip: { flexGrow: 1 },
});
