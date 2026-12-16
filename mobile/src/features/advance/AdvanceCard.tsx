import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { StyleSheet } from 'react-native';
import { Text } from 'react-native-paper';
import { useCancelAdvance } from '../../api/generated/endpoints/avans/avans';
import type { AdvanceRequestDto } from '../../api/generated/model';
import { BigButton } from '../../components/BigButton';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { Tag } from '../../components/Tag';
import { formatMoney } from '../../lib/format';
import { invalidateByPrefix } from '../../lib/invalidate';
import { formatTurkeyDate } from '../../lib/turkeyTime';
import { useSubmitGuard } from '../auth/useSubmitGuard';
import { lastPayableDayText } from './advanceDates';
import { describeAdvanceError, isStateError, isUncertain } from './advanceErrors';
import { advanceStatusText, advanceStatusTone } from './advanceLabels';
import { ADVANCE_PREFIX, LEDGER_PREFIX } from './advanceQueries';

/** Çiftçinin kendi talebi: durum, tutar, tarih, red gerekçesi, onaylıysa son ödeme günü ve (izin varsa) iptal. */
export function AdvanceCard({ advance: a }: { advance: AdvanceRequestDto }) {
  const client = useQueryClient();
  const cancel = useCancelAdvance();
  const guard = useSubmitGuard();
  const [asking, setAsking] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // İptal: onay penceresiyle, gerekçe istenmeden (çiftçi kendi talebini gerekçesiz iptal eder).
  // Hata kartın gövdesinde durur: liste yenilenince iptal düğmesi kalksa da mesaj kaybolmaz.
  const runCancel = () =>
    guard(async () => {
      setAsking(false);
      setError(null);
      try {
        await cancel.mutateAsync({ id: a.id, data: { reason: null } });
        await Promise.all([
          invalidateByPrefix(client, ADVANCE_PREFIX),
          invalidateByPrefix(client, LEDGER_PREFIX),
        ]);
      } catch (e) {
        setError(
          isUncertain(e)
            ? 'Bağlantı koptu. Talep iptal edilmiş olabilir; liste yenileniyor. İptal olmadıysa tekrar deneyin.'
            : describeAdvanceError(e),
        );
        if (isUncertain(e) || isStateError(e)) void invalidateByPrefix(client, ADVANCE_PREFIX);
      }
    });

  const lastDay = lastPayableDayText(a.expiresAt);
  const status = advanceStatusText(a);
  const expired = a.status === 'Approved' && a.isExpiredNow;
  const label = [
    `${status}. ${formatMoney(a.amount)}`,
    `Talep tarihi ${formatTurkeyDate(a.requestedAt)}`,
    a.status === 'Rejected' && a.decisionNote ? `Red gerekçesi: ${a.decisionNote}` : null,
    a.status === 'Approved' && !expired && lastDay ? `Son ödeme günü ${lastDay}` : null,
  ]
    .filter(Boolean)
    .join('. ');
  return (
    <InfoCard
      accessibilityLabel={label}
      footer={
        a.canCancel ? (
          <>
            <BigButton mode="outlined" loading={cancel.isPending} onPress={() => setAsking(true)}>
              Talebi iptal et
            </BigButton>
            <ConfirmDialog
              visible={asking}
              title="Talep iptal edilsin mi?"
              message={`${formatMoney(a.amount)} tutarındaki avans talebiniz iptal edilir. Bunu geri alamazsınız; gerekirse yeniden talep edersiniz.`}
              confirmLabel="Evet, iptal et"
              onConfirm={() => void runCancel()}
              onCancel={() => setAsking(false)}
            />
          </>
        ) : undefined
      }
    >
      {error && <Notice kind="error">{error}</Notice>}
      <Tag tone={advanceStatusTone(a)}>{status}</Tag>
      <Text variant="headlineSmall" style={styles.amount}>
        {formatMoney(a.amount)}
      </Text>
      <Text variant="bodyMedium">{`Talep tarihi: ${formatTurkeyDate(a.requestedAt)}`}</Text>
      {a.note && <Text variant="bodyMedium">{`Notunuz: ${a.note}`}</Text>}
      {a.status === 'Requested' && <Text variant="bodyLarge">Kooperatifin onayı bekleniyor.</Text>}
      {a.status === 'Rejected' && (
        <Text variant="bodyLarge">
          {a.decisionNote ? `Red gerekçesi: ${a.decisionNote}` : 'Talebiniz reddedildi.'}
        </Text>
      )}
      {a.status === 'Approved' && !expired && (
        <Text variant="bodyLarge" style={styles.strong}>
          {lastDay
            ? `Son ödeme günü: ${lastDay}. Parayı bu günün sonuna kadar kasadan alın.`
            : 'Parayı kasadan alabilirsiniz.'}
        </Text>
      )}
      {expired && (
        <Text variant="bodyLarge">
          Ödeme süresi doldu; bu avans ödenmez. Gerekirse yeniden talep edin.
        </Text>
      )}
      {a.status === 'Expired' && (
        <Text variant="bodyLarge">Süresi içinde alınmadığı için iptal oldu.</Text>
      )}
      {a.status === 'Paid' && (
        <Text variant="bodyLarge">
          {`Ödendi${a.paidAt ? `: ${formatTurkeyDate(a.paidAt)}` : ''}. Tutar hesabınıza borç yazıldı.`}
        </Text>
      )}
      {a.status === 'Cancelled' && a.cancelReason && (
        <Text variant="bodyMedium">{`İptal gerekçesi: ${a.cancelReason}`}</Text>
      )}
      {a.status === 'Reversed' && (
        <Text variant="bodyLarge">Ödeme geri alındı; hesabınızdaki borç düzeltildi.</Text>
      )}
    </InfoCard>
  );
}

const styles = StyleSheet.create({
  amount: { fontWeight: '700' },
  strong: { fontWeight: '700' },
});
