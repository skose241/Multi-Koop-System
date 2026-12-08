import { DownOutlined, UserOutlined } from '@ant-design/icons';
import { App, Button, Dropdown, Layout, Menu, Spin, Typography } from 'antd';
import { Suspense, useMemo } from 'react';
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { NotificationBell } from '../features/notifications/NotificationBell';
import { getVisibleMenuItems } from './menuConfig';

const { Header, Sider, Content } = Layout;

export function AppLayout() {
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const { me, hasAnyPermission, signOut } = useAuth();
  const { message } = App.useApp();
  const items = useMemo(
    () =>
      getVisibleMenuItems(hasAnyPermission).map((i) => ({
        key: i.path,
        icon: i.icon,
        label: <Link to={i.path}>{i.label}</Link>,
      })),
    // hasAnyPermission her `me` değişiminde yeniden üretilir.
    [hasAnyPermission],
  );
  // En uzun eşleşen yol seçili olur (örn. /haneler/ice-aktar, /haneler'den önce).
  const selected = items
    .filter((i) => pathname === i.key || (i.key !== '/' && pathname.startsWith(`${i.key}/`)))
    .sort((a, b) => b.key.length - a.key.length)[0]?.key;

  return (
    <Layout style={{ minHeight: '100%' }}>
      <Sider breakpoint="lg" collapsedWidth={0} theme="light">
        <Typography.Title level={4} style={{ margin: 16 }}>
          Multi-Koop
        </Typography.Title>
        <Menu mode="inline" items={items} selectedKeys={selected ? [selected] : []} />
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
