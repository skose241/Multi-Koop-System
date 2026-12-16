import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useInfiniteQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { StyleSheet, View } from 'react-native';
import { Text } from 'react-native-paper';
import {
  getListMyNotificationsQueryKey,
  listMyNotifications,
  useMarkAllNotificationsRead,
  useMarkNotificationRead,
} from '../../api/generated/endpoints/bildirimler/bildirimler';
import type { NotificationDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { InfiniteList } from '../../components/InfiniteList';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { Tag } from '../../components/Tag';
import { describeError } from '../../lib/errorMessages';
import { formatTurkeyDateTime } from '../../lib/turkeyTime';
import type { AppStackParamList } from '../../navigation/types';
import { PAGE_SIZE, mergePages, nextPageParam } from '../shared/paging';
import {
  isAdvanceType,
  isSecurityType,
  notificationTarget,
  notificationTypeLabel,
} from './notificationTypes';
import { invalidateNotifications } from './invalidate';
import { invalidateByPrefix } from '../../lib/invalidate';
import { ADVANCE_PREFIX } from '../advance/advanceQueries';

type Props = NativeStackScreenProps<AppStackParamList, 'Notifications'>;

export default function NotificationsScreen({ navigation }: Props) {
  const { hasPermission } = useAuth();
  const client = useQueryClient();
  const [unreadOnly, setUnreadOnly] = useState(false);
  const base = { pageSize: PAGE_SIZE, ...(unreadOnly ? { unreadOnly: true } : {}) };
  const query = useInfiniteQuery({
    queryKey: [...getListMyNotificationsQueryKey(base), 'infinite'],
    initialPageParam: 1,
    queryFn: async ({ pageParam }) =>
      (await listMyNotifications({ ...base, page: pageParam })).data,
    getNextPageParam: (last, all) => nextPageParam(last, all),
  });
  const markRead = useMarkNotificationRead({
    mutation: { onSuccess: () => invalidateNotifications(client) },
  });
  const markAll = useMarkAllNotificationsRead({
    mutation: { onSuccess: () => invalidateNotifications(client) },
  });
  const items = mergePages(query.data?.pages, (x) => x.id);
  const unread = Number(query.data?.pages[0]?.unreadCount ?? 0);
  const actionError = markRead.error ?? markAll.error;

  const open = (n: NotificationDto) => {
    if (!n.isRead) markRead.mutate({ id: n.id });
    const target = notificationTarget(n.type, hasPermission);
    if (target) {
      // Avans bildirimi: önbellekteki eski talep durumu kalmasın.
      if (isAdvanceType(n.type)) void invalidateByPrefix(client, ADVANCE_PREFIX);
      // Türü ekran adına eşlenmiş sabit bir hedef; parametreler tipli.
      if (target.screen === 'Animals') navigation.navigate('Animals', target.params);
      else navigation.navigate(target.screen);
    }
  };

  return (
    <InfiniteList<NotificationDto>
      query={query}
      items={items}
      keyExtractor={(n) => n.id}
      emptyText={unreadOnly ? 'Okunmamış bildirim yok.' : 'Bildirim yok.'}
      header={
        <View style={styles.gap}>
          <Text variant="titleLarge" accessibilityRole="header">
            {unread > 0 ? `${unread} okunmamış bildirim` : 'Okunmamış bildirim yok'}
          </Text>
          {actionError && <Notice kind="error">{describeError(actionError)}</Notice>}
          <BigButton
            mode="outlined"
            disabled={unread === 0}
            loading={markAll.isPending}
            onPress={() => markAll.mutate()}
          >
            Tümünü okundu işaretle
          </BigButton>
          <View style={styles.row}>
            <BigButton
              mode={unreadOnly ? 'outlined' : 'contained'}
              style={styles.flex}
              onPress={() => setUnreadOnly(false)}
            >
              Hepsi
            </BigButton>
            <BigButton
              mode={unreadOnly ? 'contained' : 'outlined'}
              style={styles.flex}
              onPress={() => setUnreadOnly(true)}
            >
              Okunmamışlar
            </BigButton>
          </View>
        </View>
      }
      renderItem={(n) => {
        const target = notificationTarget(n.type, hasPermission);
        const typeLabel = notificationTypeLabel(n.type);
        return (
          <InfoCard
            onPress={() => open(n)}
            accessibilityLabel={`${n.isRead ? 'Okundu' : 'Okunmadı'}. ${n.title}. ${n.body}. ${formatTurkeyDateTime(n.createdAt)}${target ? `. ${target.text}` : ''}`}
            footer={
              !n.isRead && (
                <BigButton
                  mode="outlined"
                  disabled={markRead.isPending}
                  onPress={() => markRead.mutate({ id: n.id })}
                >
                  Okundu işaretle
                </BigButton>
              )
            }
          >
            <View style={styles.row}>
              {!n.isRead && <Tag tone="good">Yeni</Tag>}
              {typeLabel && (
                <Tag tone={isSecurityType(n.type) ? 'warn' : 'neutral'}>{typeLabel}</Tag>
              )}
            </View>
            <Text variant="titleMedium" style={n.isRead ? undefined : styles.unread}>
              {n.title}
            </Text>
            <Text variant="bodyLarge">{n.body}</Text>
            <Text variant="bodyMedium">{formatTurkeyDateTime(n.createdAt)}</Text>
            {target && <Text variant="bodyMedium" style={styles.link}>{`${target.text} ›`}</Text>}
          </InfoCard>
        );
      }}
    />
  );
}

const styles = StyleSheet.create({
  gap: { gap: 12 },
  row: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  flex: { flexGrow: 1, flexBasis: 140 },
  unread: { fontWeight: '700' },
  link: { color: '#1B5E20', fontWeight: '700' },
});
