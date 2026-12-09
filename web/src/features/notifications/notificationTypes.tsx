import { Tag } from 'antd';
import { Link } from 'react-router-dom';

interface TypeMeta {
  label: string;
  color: string;
  link?: { to: string; text: string };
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
};

/** Bildirim türüne göre etiket ve ilgili sayfaya bağlantı (bilinmeyen türlerde hiçbiri gösterilmez). */
export function NotificationTypeTag({ type }: { type: string }) {
  const meta = TYPES[type];
  return meta ? <Tag color={meta.color}>{meta.label}</Tag> : null;
}

export function NotificationLink({ type, onClick }: { type: string; onClick?: () => void }) {
  const link = TYPES[type]?.link;
  return link ? (
    <Link to={link.to} onClick={onClick} style={{ fontSize: 12 }}>
      {link.text}
    </Link>
  ) : null;
}
