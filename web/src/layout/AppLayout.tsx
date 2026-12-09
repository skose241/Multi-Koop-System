import { DownOutlined, UserOutlined } from '@ant-design/icons';
import { App, Button, Dropdown, Layout, Menu, Spin, Typography } from 'antd';
import { Suspense, useMemo } from 'react';
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom';
import type { ItemType } from 'antd/es/menu/interface';
import { useAuth } from '../auth/AuthContext';
import { NotificationBell } from '../features/notifications/NotificationBell';
import { buildMenuTree, getVisibleMenuItems, type MenuNode } from './menuConfig';

const { Header, Sider, Content } = Layout;

export function AppLayout() {
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const { me, hasAnyPermission, signOut } = useAuth();
  const { message } = App.useApp();
  const { items, leafKeys, groupKeys } = useMemo(() => {
    const tree = buildMenuTree(getVisibleMenuItems(hasAnyPermission));
    const toItem = (n: MenuNode): ItemType =>
      n.children
        ? { key: n.key, icon: n.icon, label: n.label, children: n.children.map(toItem) }
        : { key: n.key, icon: n.icon, label: <Link to={n.path!}>{n.label}</Link> };
    const leaves = tree.flatMap((n) => n.children ?? [n]).map((n) => n.key);
    return {
      items: tree.map(toItem),
      leafKeys: leaves,
      groupKeys: tree.filter((n) => n.children).map((n) => n.key),
    };
    // hasAnyPermission her `me` değişiminde yeniden üretilir.
  }, [hasAnyPermission]);
  // En uzun eşleşen yol seçili olur (örn. /haneler/ice-aktar, /haneler'den önce).
  const selected = leafKeys
    .filter((k) => pathname === k || (k !== '/' && pathname.startsWith(`${k}/`)))
    .sort((a, b) => b.length - a.length)[0];

  return (
    <Layout style={{ minHeight: '100%' }}>
      <Sider breakpoint="lg" collapsedWidth={0} theme="light">
        <Typography.Title level={4} style={{ margin: 16 }}>
          Multi-Koop
        </Typography.Title>
        <Menu
          mode="inline"
          items={items}
          defaultOpenKeys={groupKeys}
          selectedKeys={selected ? [selected] : []}
        />
      </Sider>
      <Layout>
        <Header
          style={{
            background: '#fff',
            padding: '0 24px',
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
          }}
        >
          <Typography.Text strong>Kooperatif Yönetim Paneli</Typography.Text>
          <div style={{ display: 'flex', alignItems: 'center', gap: 16 }}>
            <NotificationBell />
            <Dropdown
              menu={{
                items: [
                  { key: 'pin', label: 'PIN değiştir', onClick: () => navigate('/pin-degistir') },
                  {
                    key: 'logout',
                    label: 'Çıkış yap',
                    onClick: () => {
                      void signOut().then((done) => {
                        if (done) navigate('/giris', { replace: true });
                        else void message.warning('Çıkış sunucuda tamamlanamadı, tekrar deneyin.');
                      });
                    },
                  },
                ],
              }}
            >
              <Button type="text" icon={<UserOutlined />}>
                {me?.fullName} <DownOutlined />
              </Button>
            </Dropdown>
          </div>
        </Header>
        <Content style={{ margin: 24 }}>
          <Suspense fallback={<Spin style={{ display: 'block', margin: '48px auto' }} />}>
            <Outlet />
          </Suspense>
        </Content>
      </Layout>
    </Layout>
  );
}
