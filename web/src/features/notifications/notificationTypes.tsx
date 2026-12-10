import { Tag } from 'antd';
import { Link } from 'react-router-dom';
import { useAuth } from '../../auth/AuthContext';

interface TypeMeta {
  label: string;
  color: string;
  link?: { to: string; text: string; permission?: string };
}

const TYPES: Record<string, TypeMeta> = {
  'prices.changed': {
    label: 'Fiyat',
    color: 'blue',
    link: { to: '/fiyatlar', text: 'Fiyatlara git' },
  },
  'prices.change_voided': {
    label: 'Fiyat iptali',
    color: 'orange',
    link: { to: '/fiyatlar', text: 'Fiyatlara git' },
  },
  'milk.recorded': {
    label: 'Süt kaydı',
    color: 'green',
    link: { to: '/sutum', text: 'Sütüm sayfasına git', permission: 'Milk.Record.View.Own' },
  },
  'milk.corrected': {
    label: 'Süt düzeltmesi',
    color: 'orange',
    link: { to: '/sutum', text: 'Sütüm sayfasına git', permission: 'Milk.Record.View.Own' },
  },
  'vet.reminder': {
    label: 'Veteriner kontrolü',
    color: 'purple',
    link: {
      to: '/hayvanlarim?sekme=kontroller',
      text: 'Yaklaşan kontrollere git',
      permission: 'Vet.Records.View.Own',
    },
  },
};

/** Bildirim türüne göre etiket ve ilgili sayfaya bağlantı (bilinmeyen türlerde hiçbiri gösterilmez). */
export function NotificationTypeTag({ type }: { type: string }) {
  const meta = TYPES[type];
  return meta ? <Tag color={meta.color}>{meta.label}</Tag> : null;
}

export function NotificationLink({ type, onClick }: { type: string; onClick?: () => void }) {
  const { hasPermission } = useAuth();
  const link = TYPES[type]?.link;
  if (link?.permission && !hasPermission(link.permission)) return null;
  return link ? (
    <Link to={link.to} onClick={onClick} style={{ fontSize: 12 }}>
      {link.text}
    </Link>
  ) : null;
}
