import { BellOutlined } from '@ant-design/icons';
import { Badge, Button, Empty, List, Popover, Typography } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useListMyNotifications } from '../../api/generated/endpoints/bildirimler/bildirimler';
import { formatDateTime, toNumber } from '../../lib/format';
import { NotificationLink, NotificationTypeTag } from './notificationTypes';
import { useMarkNotificationReadAction } from './useNotificationActions';

const POLL_MS = 60_000;

/** Başlıktaki bildirim simgesi + okunmamış sayısı. Okunmamış sayısı dakikada bir yenilenir. */
export function NotificationBell() {
  const [open, setOpen] = useState(false);
  const { data } = useListMyNotifications(
    { page: 1, pageSize: 5 },
    { query: { refetchInterval: POLL_MS, refetchOnWindowFocus: true } },
  );
  const markRead = useMarkNotificationReadAction();
  const unread = toNumber(data?.data.unreadCount);
  const items = data?.data.items ?? [];

  const content = (
    <div style={{ width: 320 }}>
      {items.length === 0 ? (
        <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Bildirim yok" />
      ) : (
        <List
          size="small"
          dataSource={items}
          renderItem={(n) => (
            <List.Item
              style={{ cursor: n.isRead ? 'default' : 'pointer' }}
              onClick={() => !n.isRead && markRead.mutate({ id: n.id })}
            >
              <List.Item.Meta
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
                    <NotificationLink type={n.type} onClick={() => setOpen(false)} />
                  </>
                }
              />
            </List.Item>
          )}
        />
      )}
      <div style={{ textAlign: 'right', marginTop: 8 }}>
        <Link to="/bildirimler" onClick={() => setOpen(false)}>
          Tüm bildirimler
        </Link>
      </div>
    </div>
  );

  return (
    <Popover
      content={content}
      trigger="click"
      open={open}
      onOpenChange={setOpen}
      placement="bottomRight"
    >
      <Badge count={unread} size="small" overflowCount={99}>
        <Button type="text" shape="circle" aria-label="Bildirimler" icon={<BellOutlined />} />
      </Badge>
    </Popover>
  );
}
