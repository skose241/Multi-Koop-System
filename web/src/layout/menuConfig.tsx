import {
  AuditOutlined,
  BankOutlined,
  BarChartOutlined,
  BellOutlined,
  CalendarOutlined,
  ClockCircleOutlined,
  CloudOutlined,
  ControlOutlined,
  AccountBookOutlined,
  CreditCardOutlined,
  InboxOutlined,
  ShopOutlined,
  ContactsOutlined,
  ExperimentOutlined,
  FileSearchOutlined,
  FileTextOutlined,
  ForkOutlined,
  FormOutlined,
  HeartOutlined,
  MedicineBoxOutlined,
  OrderedListOutlined,
  PlusCircleOutlined,
  ProfileOutlined,
  DollarOutlined,
  LineChartOutlined,
  WalletOutlined,
  DashboardOutlined,
  HomeOutlined,
  SafetyCertificateOutlined,
  ScheduleOutlined,
  TagOutlined,
  TagsOutlined,
  TeamOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import type { ReactNode } from 'react';
import {
  ADVANCE_VIEW_ANY,
  AUDIT_ANY,
  CASH_OPERATE_ANY,
  CASH_REPORT_ANY,
  CREDIT_SALES_ANY,
  HOUSEHOLD_VIEW_ANY,
  MILK_ENTRY_ANY,
  MY_ANIMALS_ANY,
  P,
  POOLS_VIEW_ANY,
  RESERVATION_STAFF_ANY,
  ROLES_ANY,
  SETTLEMENT_VIEW_ANY,
  USERS_ANY,
} from '../auth/permissions';

export type MenuGroupKey = 'milk' | 'vet' | 'shop' | 'cash' | 'reservations';

export const menuGroups: Record<MenuGroupKey, { label: string; icon: ReactNode }> = {
  milk: { label: 'Süt', icon: <ExperimentOutlined /> },
  vet: { label: 'Veteriner', icon: <MedicineBoxOutlined /> },
  shop: { label: 'Alışveriş ve Avans', icon: <ShopOutlined /> },
  cash: { label: 'Kasa', icon: <AccountBookOutlined /> },
  reservations: { label: 'Rezervasyonlar', icon: <ScheduleOutlined /> },
};

export interface AppMenuItem {
  key: string;
  /** Route yolu */
  path: string;
  label: string;
  icon?: ReactNode;
  /** Verilirse öğe bu menü grubunun altında görünür. */
  group?: MenuGroupKey;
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
    key: 'milk-daily',
    path: '/sut/gunluk',
    label: 'Günlük liste',
    icon: <OrderedListOutlined />,
    group: 'milk',
    permissions: [P.MilkView],
  },
  {
    key: 'milk-my-route',
    path: '/sut/listem',
    label: 'Bugünkü listem',
    icon: <ForkOutlined />,
    group: 'milk',
    permissions: [P.MilkRecordCreate],
  },
  {
    key: 'milk-entry',
    path: '/sut/kayit',
    label: 'Süt kaydı gir',
    icon: <FormOutlined />,
    group: 'milk',
    permissions: MILK_ENTRY_ANY,
  },
  {
    key: 'milk-routes',
    path: '/sut/guzergahlar',
    label: 'Güzergahlar',
    icon: <ProfileOutlined />,
    group: 'milk',
    permissions: [P.MilkRoutesManage],
  },
  {
    key: 'milk-reconciliation',
    path: '/sut/mutabakat',
    label: 'Mutabakat',
    icon: <FileSearchOutlined />,
    group: 'milk',
    permissions: [P.ReportsView],
  },
  {
    key: 'my-milk',
    path: '/sutum',
    label: 'Sütüm',
    icon: <ExperimentOutlined />,
    group: 'milk',
    permissions: [P.MilkViewOwn],
  },
  {
    key: 'vet-records',
    path: '/veteriner/islemler',
    label: 'İşlemlerim',
    icon: <FileTextOutlined />,
    group: 'vet',
    permissions: [P.VetRecordsView],
  },
  {
    key: 'vet-new-record',
    path: '/veteriner/islemler/yeni',
    label: 'Yeni işlem',
    icon: <PlusCircleOutlined />,
    group: 'vet',
    permissions: [P.VetRecordsManage],
  },
  {
    key: 'vet-payments',
    path: '/veteriner/odemeler',
    label: 'Ödeme al',
    icon: <DollarOutlined />,
    group: 'vet',
    permissions: [P.VetMarkPaid],
  },
  {
    key: 'vet-customers',
    path: '/veteriner/musteriler',
    label: 'Müşteriler',
    icon: <ContactsOutlined />,
    group: 'vet',
    permissions: [P.VetCustomersManage],
  },
  {
    key: 'vet-animals',
    path: '/veteriner/hayvanlar',
    label: 'Hayvanlar',
    icon: <TagsOutlined />,
    group: 'vet',
    permissions: [P.VetAnimalsManage],
  },
  {
    key: 'vet-prices',
    path: '/veteriner/fiyatlar',
    label: 'Fiyat listem',
    icon: <TagOutlined />,
    group: 'vet',
    permissions: [P.VetPricesManage],
  },
  {
    key: 'vet-income',
    path: '/veteriner/gelir',
    label: 'Gelir takibi',
    icon: <BarChartOutlined />,
    group: 'vet',
    permissions: [P.VetReportsView],
  },
  {
    key: 'vet-checks',
    path: '/veteriner/kontroller',
    label: 'Yaklaşan kontroller',
    icon: <ScheduleOutlined />,
    group: 'vet',
    permissions: [P.VetRecordsView],
  },
  {
    key: 'my-animals',
    path: '/hayvanlarim',
    label: 'Hayvanlarım',
    icon: <HeartOutlined />,
    permissions: MY_ANIMALS_ANY,
  },
  {
    key: 'credit-sales',
    path: '/veresiye',
    label: 'Veresiye satış',
    icon: <CreditCardOutlined />,
    group: 'shop',
    permissions: CREDIT_SALES_ANY,
  },
  {
    key: 'advances',
    path: '/avans',
    label: 'Avans talepleri',
    icon: <InboxOutlined />,
    group: 'shop',
    permissions: ADVANCE_VIEW_ANY,
  },
  {
    key: 'cash',
    path: '/kasa',
    label: 'Kasa',
    icon: <AccountBookOutlined />,
    group: 'cash',
    permissions: CASH_OPERATE_ANY,
  },
  {
    key: 'cash-reports',
    path: '/kasa/raporlar',
    label: 'Kasa raporları',
    icon: <BarChartOutlined />,
    group: 'cash',
    permissions: CASH_REPORT_ANY,
  },
  {
    key: 'reservations',
    path: '/rezervasyonlar',
    label: 'Talepler ve onay',
    icon: <OrderedListOutlined />,
    group: 'reservations',
    permissions: RESERVATION_STAFF_ANY,
  },
  {
    key: 'reservation-calendar',
    path: '/rezervasyonlar/takvim',
    label: 'Takvim',
    icon: <CalendarOutlined />,
    group: 'reservations',
    permissions: RESERVATION_STAFF_ANY,
  },
  {
    key: 'reservation-usage',
    path: '/rezervasyonlar/kullanim',
    label: 'Kullanım saatleri',
    icon: <ClockCircleOutlined />,
    group: 'reservations',
    permissions: RESERVATION_STAFF_ANY,
  },
  {
    key: 'reservation-pools',
    path: '/rezervasyonlar/havuzlar',
    label: 'Havuz durumu',
    icon: <CloudOutlined />,
    group: 'reservations',
    permissions: POOLS_VIEW_ANY,
  },
  {
    key: 'reservation-definitions',
    path: '/rezervasyonlar/tanimlar',
    label: 'Kuyu, makine ve ayarlar',
    icon: <ControlOutlined />,
    group: 'reservations',
    permissions: [P.ReservationsRulesManage],
  },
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

export interface MenuNode {
  key: string;
  label: string;
  icon?: ReactNode;
  /** Yaprak öğelerde route yolu; grupta yok. */
  path?: string;
  children?: MenuNode[];
}

/** Görünür öğeleri gruplara böler; grup, ilk üyesinin sırasında görünür, üyesi yoksa hiç görünmez. */
export function buildMenuTree(visible: AppMenuItem[]): MenuNode[] {
  const nodes: MenuNode[] = [];
  const groups = new Map<MenuGroupKey, MenuNode>();
  for (const item of visible) {
    const leaf: MenuNode = { key: item.path, label: item.label, icon: item.icon, path: item.path };
    if (!item.group) {
      nodes.push(leaf);
      continue;
    }
    let group = groups.get(item.group);
    if (!group) {
      group = {
        key: 'group:' + item.group,
        label: menuGroups[item.group].label,
        icon: menuGroups[item.group].icon,
        children: [],
      };
      groups.set(item.group, group);
      nodes.push(group);
    }
    group.children!.push(leaf);
  }
  return nodes;
}
