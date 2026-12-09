import { Alert } from 'antd';
import { Link } from 'react-router-dom';
import { formatDate, formatQuantity } from '../../lib/format';
import type { ExistingRecordHint } from './useMilkEntry';
import { sessionLabel } from './labels';

/** Kayıt hatası; çakışmada (409) mevcut kaydı gösterir ve ayrıntıya bağlantı verir. */
export function EntryErrorAlert({
  error,
}: {
  error: { message: string; existing: ExistingRecordHint | null } | null;
}) {
  if (!error) return null;
  const { existing } = error;
  return (
    <Alert
      type="error"
      showIcon
      title={error.message}
      description={
        existing ? (
          <span>
            Mevcut kayıt: {formatDate(existing.collectionDate)} {sessionLabel(existing.session)},{' '}
            {formatQuantity(existing.kg)} kg.{' '}
            <Link to={`/sut/kayitlar/${existing.id}`}>Kayıt ayrıntısını aç</Link>
          </span>
        ) : undefined
      }
    />
  );
}
