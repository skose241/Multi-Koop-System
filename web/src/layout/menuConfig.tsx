import {
  AuditOutlined,
  BankOutlined,
  BellOutlined,
  CalendarOutlined,
  DollarOutlined,
  LineChartOutlined,
  WalletOutlined,
  DashboardOutlined,
  HomeOutlined,
  SafetyCertificateOutlined,
  TeamOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import type { ReactNode } from 'react';
import {
  AUDIT_ANY,
  HOUSEHOLD_VIEW_ANY,
  P,
  ROLES_ANY,
  SETTLEMENT_VIEW_ANY,
  USERS_ANY,
} from '../auth/permissions';

export interface AppMenuItem {
  key: string;
  /** Route yolu */
  path: string;
  label: string;
  icon?: ReactNode;
  /** Öğeyi görmek için izinlerden en az biri gerekir (rol adına göre değil, izne göre). Boşsa her oturum açan görür. */
  permissions?: readonly string[];
}

/** Yan menünün tek kaynağı. Yeni sayfa eklerken yalnızca buraya ve router'a eklenir. */
export const menuItems: AppMenuItem[] = [
  { key: 'system-status', path: '/', label: 'Sistem Durumu', icon: <DashboardOutlined /> },
  {
    key: 'households',
    path: '/haneler',
    label: 'Haneler / Üyeler',
    icon: <HomeOutlined />,
    permissions: HOUSEHOLD_VIEW_ANY,
  },
  {
    key: 'member-import',
    path: '/haneler/ice-aktar',
    label: 'Excel Üye Aktarma',
    icon: <UploadOutlined />,
    permissions: [P.HouseholdsImport],
  },
  {
    key: 'my-ledger',
    path: '/cari-hesabim',
    label: 'Cari Hesabım',
    icon: <WalletOutlined />,
    permissions: [P.LedgerViewOwn],
  },
  {
    key: 'balances',
    path: '/cari-hesap',
    label: 'Cari Hesap Bakiyeleri',
    icon: <BankOutlined />,
    permissions: [P.LedgerView],
  },
  {
    key: 'opening-import',
    path: '/cari-hesap/acilis-bakiyesi',
    label: 'Açılış Bakiyesi Aktarma',
    icon: <UploadOutlined />,
    permissions: [P.LedgerOpeningBalanceImport],
  },
  { key: 'prices', path: '/fiyatlar', label: 'Fiyatlar', icon: <LineChartOutlined /> },
  {
    key: 'periods',
    path: '/donemler',
    label: 'Dönemler ve Hakediş',
    icon: <CalendarOutlined />,
    permissions: SETTLEMENT_VIEW_ANY,
  },
  {
    key: 'payouts',
    path: '/odemeler',
    label: 'Ödeme Kaydı',
    icon: <DollarOutlined />,
    permissions: [P.SettlementPayoutRecord],
  },
  {
    key: 'users',
    path: '/kullanicilar',
    label: 'Kullanıcılar',
    icon: <TeamOutlined />,
    permissions: USERS_ANY,
  },
  {
    key: 'roles',
    path: '/roller',
    label: 'Roller ve İzinler',
    icon: <SafetyCertificateOutlined />,
    permissions: ROLES_ANY,
  },
  {
    key: 'audit',
    path: '/islem-kayitlari',
    label: 'İşlem Kayıtları',
    icon: <AuditOutlined />,
    permissions: AUDIT_ANY,
  },
  { key: 'notifications', path: '/bildirimler', label: 'Bildirimler', icon: <BellOutlined /> },
];

export function getVisibleMenuItems(
  hasAnyPermission: (permissions: readonly string[]) => boolean,
): AppMenuItem[] {
  return menuItems.filter(
    (item) =>
      !item.permissions || item.permissions.length === 0 || hasAnyPermission(item.permissions),
  );
}
