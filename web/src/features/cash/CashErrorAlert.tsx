import { Alert, Button, Space } from 'antd';
import { Link } from 'react-router-dom';
import { ApiError } from '../../api/errors';
import { describeError } from '../../lib/errorMessages';

/**
 * Kasa işlemi hatası. `cash_day_stale` ve `cash_day_not_open` için kullanıcıyı doğru eyleme yönlendirir:
 * önceki günü kapatmak ya da yeni gün açmak (kasa ekranında doğrudan, başka ekranlarda kasa ekranına bağlantı).
 */
export function CashErrorAlert({
  error,
  onCloseDay,
  onOpenDay,
  style,
}: {
  error: unknown;
  onCloseDay?: () => void;
  onOpenDay?: () => void;
  style?: React.CSSProperties;
}) {
  if (!error) return null;
  const code = error instanceof ApiError ? error.code : undefined;
  let action: React.ReactNode = null;
  if (code === 'cash_day_stale') {
    action = onCloseDay ? (
      <Button size="small" type="primary" onClick={onCloseDay}>
        Önceki günü kapat
      </Button>
    ) : (
      <Link to="/kasa">Kasa ekranında günü kapatın</Link>
    );
  } else if (code === 'cash_day_not_open') {
    action = onOpenDay ? (
      <Button size="small" type="primary" onClick={onOpenDay}>
        Gün aç
      </Button>
    ) : (
      <Link to="/kasa">Kasa ekranında gün açın</Link>
    );
  }
  return (
    <Alert
      type="error"
      showIcon
      style={style}
      title={describeError(error)}
      description={action ? <Space>{action}</Space> : undefined}
    />
  );
}
