import { Alert, Badge, Button, Card, List, Switch, Typography } from 'antd';
import { useState } from 'react';
import { useListMyNotifications } from '../../api/generated/endpoints/bildirimler/bildirimler';
import { describeError } from '../../lib/errorMessages';
import { formatDateTime, toNumber } from '../../lib/format';
import { NotificationLink, NotificationTypeTag } from './notificationTypes';
import {
  useMarkAllNotificationsReadAction,
  useMarkNotificationReadAction,
} from './useNotificationActions';

const PAGE_SIZE = 20;

export default function NotificationsPage() {
  const [page, setPage] = useState(1);
  const [unreadOnly, setUnreadOnly] = useState(false);
  const { data, isPending, error } = useListMyNotifications({
    page,
    pageSize: PAGE_SIZE,
    ...(unreadOnly ? { unreadOnly: true } : {}),
  });
  const markRead = useMarkNotificationReadAction();
  const markAll = useMarkAllNotificationsReadAction();
  const unread = toNumber(data?.data.unreadCount);

  return (
    <Card
      title={`Bildirimler${unread > 0 ? ` (${unread} okunmamış)` : ''}`}
      extra={
        <>
          <Switch
            checked={unreadOnly}
            onChange={(v) => {
              setUnreadOnly(v);
              setPage(1);
            }}
          />{' '}
          Yalnızca okunmamışlar{' '}
          <Button
            style={{ marginLeft: 16 }}
            disabled={unread === 0}
            loading={markAll.isPending}
            onClick={() => markAll.mutate()}
          >
            Tümünü okundu işaretle
          </Button>
        </>
      }
    >
      {error && <Alert type="error" showIcon title={describeError(error)} />}
      <List
        loading={isPending}
        locale={{ emptyText: 'Bildirim yok' }}
        dataSource={data?.data.items ?? []}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: toNumber(data?.data.totalCount),
          onChange: setPage,
          showSizeChanger: false,
        }}
        renderItem={(n) => (
          <List.Item
            actions={
              n.isRead
                ? []
                : [
                    <Button key="read" size="small" onClick={() => markRead.mutate({ id: n.id })}>
                      Okundu işaretle
                    </Button>,
                  ]
            }
          >
            <List.Item.Meta
              avatar={<Badge status={n.isRead ? 'default' : 'processing'} />}
              title={
                <>
                  <NotificationTypeTag type={n.type} />
                  <Typography.Text strong={!n.isRead}>{n.title}</Typography.Text>
                </>
              }
              description={
                <>
                  <div>{n.body}</div>
                  <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                    {formatDateTime(n.createdAt)}
                  </Typography.Text>{' '}
                  <NotificationLink type={n.type} />
                </>
              }
            />
          </List.Item>
        )}
      />
    </Card>
  );
}
