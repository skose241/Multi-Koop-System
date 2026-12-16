import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useInfiniteQuery } from '@tanstack/react-query';
import { StyleSheet, View } from 'react-native';
import { Text } from 'react-native-paper';
import {
  getListAdvanceRequestsQueryKey,
  listAdvanceRequests,
} from '../../api/generated/endpoints/avans/avans';
import type { AdvanceRequestDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { InfiniteList } from '../../components/InfiniteList';
import { Notice } from '../../components/Notice';
import { Screen } from '../../components/Screen';
import type { AppStackParamList } from '../../navigation/types';
import { PAGE_SIZE, mergePages, nextPageParam } from '../shared/paging';
import { AdvanceCard } from './AdvanceCard';
import { isOpenAdvance } from './advanceLabels';

type Props = NativeStackScreenProps<AppStackParamList, 'MyAdvances'>;

/**
 * Taleplerim. Personel (kasiyer, muhasebe) sunucuda TÜM hanelerin taleplerini görür; bu ekran her zaman kişinin KENDİ
 * hanesini ister (`householdId`), yoksa personel başkalarının taleplerini kendi talebi sanardı.
 */
export default function MyAdvancesScreen({ navigation }: Props) {
  const { me } = useAuth();
  const householdId = me?.householdId ?? null;
  const base = { householdId: householdId ?? '', pageSize: PAGE_SIZE };
  const query = useInfiniteQuery({
    queryKey: [...getListAdvanceRequestsQueryKey(base), 'infinite'],
    enabled: householdId !== null,
    initialPageParam: 1,
    // Ekran her açılışta (bildirimden gelişte de) sunucudan taze okur; önbellekteki eski durum kalmaz.
    staleTime: 0,
    refetchOnMount: 'always',
    queryFn: async ({ pageParam }) =>
      (await listAdvanceRequests({ ...base, page: pageParam })).data,
    getNextPageParam: (last, all) => nextPageParam(last, all),
  });

  if (householdId === null) {
    return (
      <Screen>
        <Notice kind="info">Hesabınıza bağlı bir hane yok.</Notice>
      </Screen>
    );
  }

  const items = mergePages(query.data?.pages, (x) => x.id);
  const hasOpen = items[0] ? isOpenAdvance(items[0]) : false;

  return (
    <InfiniteList<AdvanceRequestDto>
      query={query}
      items={items}
      keyExtractor={(a) => a.id}
      renderItem={(a) => <AdvanceCard advance={a} />}
      emptyText="Henüz avans talebiniz yok."
      header={
        <View style={styles.gap}>
          <Text variant="titleLarge" accessibilityRole="header">
            Avans taleplerim
          </Text>
          {query.data !== undefined &&
            (hasOpen ? (
              <Notice kind="info">
                Açık bir talebiniz var. Yeni talep için önce o sonuçlanmalı ya da iptal edilmeli.
              </Notice>
            ) : (
              <BigButton onPress={() => navigation.navigate('AdvanceRequest')}>
                Avans iste
              </BigButton>
            ))}
        </View>
      }
    />
  );
}

const styles = StyleSheet.create({ gap: { gap: 12 } });
