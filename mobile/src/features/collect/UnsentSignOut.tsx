import { useEffect, useState } from 'react';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { getOfflineStore } from '../../offline/store';

/** Telefonda gönderilmemiş (bekleyen + sorunlu) kayıt sayısı; `active` iken okunur. Okunamazsa null. */
export function useUnsentCount(active: boolean, userId?: string | null): number | null {
  const [count, setCount] = useState<number | null>(null);
  useEffect(() => {
    if (!active) return;
    let cancelled = false;
    getOfflineStore()
      .then((repo) => repo.countUnsent(userId ?? undefined))
      .then(
        (c) => !cancelled && setCount(c.pending + c.problem),
        () => !cancelled && setCount(null),
      );
    return () => {
      cancelled = true;
    };
  }, [active, userId]);
  return active ? count : null;
}

export function unsentMessage(count: number): string {
  return `Telefonda gönderilmemiş ${count} süt kaydı var. Çıkış yaparsanız bu kayıtlar telefonda kalır ve yalnızca aynı kişi yeniden giriş yapınca gönderilir. Önce göndermeniz iyi olur.`;
}

/** Çıkış onayı: bekleyen kayıt varsa sayıyla uyarır ve önce göndermeyi önerir. */
export function SignOutDialog({
  visible,
  userId,
  title,
  message,
  confirmLabel,
  onCancel,
  onConfirm,
  onSendFirst,
}: {
  visible: boolean;
  /** Verilmezse telefondaki tüm kullanıcıların gönderilmemiş kayıtları sayılır. */
  userId?: string | null;
  title: string;
  message: string;
  confirmLabel: string;
  onCancel: () => void;
  onConfirm: () => void;
  onSendFirst?: () => void;
}) {
  const count = useUnsentCount(visible, userId);
  const unsent = count !== null && count > 0;
  return (
    <ConfirmDialog
      visible={visible}
      title={unsent ? 'Gönderilmemiş kayıt var' : title}
      message={unsent ? `${unsentMessage(count)}\n\n${message}` : message}
      confirmLabel={unsent ? 'Yine de çık' : confirmLabel}
      onCancel={onCancel}
      onConfirm={onConfirm}
      extraLabel={unsent && onSendFirst ? 'Önce gönder' : undefined}
      onExtra={onSendFirst}
    />
  );
}
