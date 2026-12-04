import { DashboardOutlined } from '@ant-design/icons';
import type { ReactNode } from 'react';

export interface AppMenuItem {
  key: string;
  /** Route yolu */
  path: string;
  label: string;
  icon?: ReactNode;
  /** İleride: bu öğeyi görmek için gereken izin (rol adına göre değil, izne göre). */
  permission?: string;
}

/** Yan menünün tek kaynağı. Yeni sayfa eklerken yalnızca buraya ve router'a eklenir. */
export const menuItems: AppMenuItem[] = [
  { key: 'system-status', path: '/', label: 'Sistem Durumu', icon: <DashboardOutlined /> },
];

/** İzin altyapısı gelince `hasPermission` gerçek kontrolle değişir. */
export function getVisibleMenuItems(
  hasPermission: (permission: string) => boolean = () => true,
): AppMenuItem[] {
  return menuItems.filter((item) => !item.permission || hasPermission(item.permission));
}
