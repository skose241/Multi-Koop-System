import { Layout, Menu, Spin, Typography } from 'antd';
import { Suspense, useMemo } from 'react';
import { Link, Outlet, useLocation } from 'react-router-dom';
import { getVisibleMenuItems } from './menuConfig';

const { Header, Sider, Content } = Layout;

export function AppLayout() {
  const { pathname } = useLocation();
  const items = useMemo(
    () =>
      getVisibleMenuItems().map((i) => ({
        key: i.path,
        icon: i.icon,
        label: <Link to={i.path}>{i.label}</Link>,
      })),
    [],
  );
  const selected = items.find((i) => i.key === pathname)?.key;

  return (
    <Layout style={{ minHeight: '100%' }}>
      <Sider breakpoint="lg" collapsedWidth={0} theme="light">
        <Typography.Title level={4} style={{ margin: 16 }}>
          Multi-Koop
        </Typography.Title>
        <Menu mode="inline" items={items} selectedKeys={selected ? [selected] : []} />
      </Sider>
      <Layout>
        <Header style={{ background: '#fff', padding: '0 24px' }}>
          <Typography.Text strong>Kooperatif Yönetim Paneli</Typography.Text>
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
