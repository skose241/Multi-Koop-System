import { App } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import {
  useMarkAllNotificationsRead,
  useMarkNotificationRead,
} from '../../api/generated/endpoints/bildirimler/bildirimler';
import { describeError } from '../../lib/errorMessages';
import { invalidateByPrefix } from '../../lib/queryHelpers';

export function useMarkNotificationReadAction() {
  const client = useQueryClient();
  const { message } = App.useApp();
  return useMarkNotificationRead({
    mutation: {
      onSuccess: () => invalidateByPrefix(client, '/api/notifications'),
      onError: (e) => void message.error(describeError(e)),
    },
  });
}

export function useMarkAllNotificationsReadAction() {
  const client = useQueryClient();
  const { message } = App.useApp();
  return useMarkAllNotificationsRead({
    mutation: {
      onSuccess: () => invalidateByPrefix(client, '/api/notifications'),
      onError: (e) => void message.error(describeError(e)),
    },
  });
}
