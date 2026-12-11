import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useState } from 'react';
import { Text } from 'react-native-paper';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { Screen } from '../../components/Screen';
import { Tag } from '../../components/Tag';
import { useNotice } from '../../components/useNotice';
import { formatKg } from '../../lib/format';
import { formatTurkeyDate, formatTurkeyDateTime } from '../../lib/turkeyTime';
import type { AppStackParamList } from '../../navigation/types';
import { toGrams } from '../../offline/kg';
import { useOffline } from '../../offline/OfflineContext';
import type { RoundSummary } from '../../offline/syncEngine';
import type { QueueRow } from '../../offline/types';
import { OfflineBanner } from './OfflineBanner';
import { sessionLabel } from './labels';

type Props = NativeStackScreenProps<AppStackParamList, 'CollectQueue'>;

/** Eşitleme turunun sonucunu sade bir cümleye çevirir. */
export function summaryText(s: RoundSummary): { kind: 'error' | 'info'; text: string } {
  if (s.noSession) {
    return {
      kind: 'info',
      text: 'Şu an gönderilemiyor: oturum doğrulanamadı. İnternete bağlanınca kendiliğinden gönderilir.',
    };
  }
  if (s.auth) {
    return {
      kind: 'error',
      text: 'Oturum doğrulanamadı. Kayıtlar telefonda duruyor; yeniden giriş yapınca gönderilir.',
    };
  }
  if (s.network) {
    return {
      kind: 'info',
      text: 'İnternet yok. Kayıtlar telefonda duruyor, bağlantı gelince gönderilecek.',
    };
  }
  if (s.server) {
    return {
      kind: 'info',
      text: 'Sunucuya ulaşılamadı. Kayıtlar telefonda duruyor, biraz sonra yeniden denenecek.',
    };
  }
  if (s.dbError) {
    return { kind: 'error', text: 'Telefondaki veritabanında sorun var. Tekrar deneyin.' };
  }
  if (s.requests === 0) return { kind: 'info', text: 'Gönderilecek kayıt yok.' };
  const parts = [`${s.sent} kayıt gönderildi`];
  if (s.conflicts > 0) parts.push(`${s.conflicts} çakışma`);
  if (s.problems > 0) parts.push(`${s.problems} sorunlu`);
  if (s.transient > 0) parts.push(`${s.transient} kayıt bekliyor`);
  return { kind: s.problems + s.conflicts > 0 ? 'error' : 'info', text: `${parts.join(', ')}.` };
}

export default function CollectQueueScreen({ navigation }: Props) {
  const auth = useAuth();
  const o = useOffline();
  const [result, setResult, tick] = useNotice<{ kind: 'error' | 'info'; text: string }>();
  const [syncing, setSyncing] = useState(false);
  const [deleting, setDeleting] = useState<QueueRow | null>(null);
  const [dismissing, setDismissing] = useState<QueueRow | null>(null);

  const problems = o.queue.filter((q) => q.status === 'problem');
  const pending = o.queue.filter((q) => q.status === 'pending');

  const send = async () => {
    setSyncing(true);
    setResult(null);
    try {
      setResult(summaryText(await o.syncNow()));
    } finally {
      setSyncing(false);
    }
  };

  return (
    <Screen scrollToTopKey={tick} onRefresh={send}>
      <OfflineBanner />
      <InfoCard title="Gönderim">
        <Text variant="titleMedium">{`Gönderilecek: ${pending.length}`}</Text>
        <Text variant="titleMedium">{`Sorunlu: ${problems.length}`}</Text>
        <Text variant="bodyMedium">
          {o.lastSyncAt
            ? `Son başarılı gönderim: ${formatTurkeyDateTime(o.lastSyncAt)}`
            : 'Henüz gönderim yapılmadı.'}
        </Text>
      </InfoCard>
      {result && <Notice kind={result.kind}>{result.text}</Notice>}
      <BigButton loading={syncing} onPress={() => void send()}>
        Şimdi gönder
      </BigButton>

      {problems.length > 0 && (
        <Text variant="titleLarge" accessibilityRole="header">
          Sorunlu kayıtlar
        </Text>
      )}
      {problems.map((row) => (
        <ProblemCard
          key={row.clientId}
          row={row}
          canGoCorrect={auth.status === 'authenticated' && o.online}
          onDismiss={() => {
            // Sistemde aynı değer varsa kayıp yok: sormadan kapanır. Diğer her durumda muhasebeye söylendiği sorulur.
            if (isSameValueConflict(row)) void o.dismissProblem(row.clientId);
            else setDismissing(row);
          }}
          onRetry={() => void o.retryProblem(row.clientId)}
          onCorrect={() =>
            navigation.navigate('CollectCorrect', {
              recordId: row.existingRecordId!,
              suggestedKg: row.kg,
              queueId: row.clientId,
            })
          }
        />
      ))}

      {pending.length > 0 && (
        <Text variant="titleLarge" accessibilityRole="header">
          Gönderilecek kayıtlar
        </Text>
      )}
      {pending.length === 0 && problems.length === 0 && (
        <Notice kind="info">Telefonda gönderilmemiş kayıt yok.</Notice>
      )}
      {pending.map((row) => (
        <InfoCard key={row.clientId} title={`${row.memberNo} · ${row.displayName}`}>
          <Text variant="bodyLarge">{`${formatTurkeyDate(row.collectionDate)} · ${sessionLabel(row.session)}`}</Text>
          <Text variant="titleLarge">{formatKg(row.kg)}</Text>
          <Tag tone="warn">Telefonda, gönderilecek</Tag>
          {row.sendStarted ? (
            <Text variant="bodyMedium">
              Gönderildi mi bilinmiyor; sonuç bekleniyor. Sunucuya yazılmış olabileceği için bu
              arada değiştirilemez.
            </Text>
          ) : (
            <>
              <BigButton
                mode="outlined"
                onPress={() =>
                  navigation.navigate('CollectEntry', {
                    householdId: row.householdId,
                    date: row.collectionDate,
                    session: row.session,
                  })
                }
              >
                Değiştir
              </BigButton>
              <BigButton mode="outlined" onPress={() => setDeleting(row)}>
                Sil
              </BigButton>
            </>
          )}
          {row.lastErrorMessage && (
            <Text variant="bodyMedium">{`Neden bekliyor: ${row.lastErrorMessage}`}</Text>
          )}
        </InfoCard>
      ))}

      <ConfirmDialog
        visible={dismissing !== null}
        title="Kapatılsın mı?"
        message={dismissing ? dismissMessage(dismissing) : ''}
        confirmLabel="Evet, söyledim"
        cancelLabel="Vazgeç"
        onCancel={() => setDismissing(null)}
        onConfirm={() => {
          const row = dismissing;
          setDismissing(null);
          if (row) void o.dismissProblem(row.clientId);
        }}
      />
      <ConfirmDialog
        visible={deleting !== null}
        title="Kayıt silinsin mi?"
        message="Bu kayıt henüz gönderilmedi. Silerseniz telefondan kalkar."
        confirmLabel="Evet, sil"
        onCancel={() => setDeleting(null)}
        onConfirm={() => {
          const row = deleting;
          setDeleting(null);
          if (!row) return;
          void o.deleteEntry(row.clientId).then((r) => {
            if (r === 'locked') {
              setResult({
                kind: 'error',
                text: 'Bu kayıt gönderilmeye başlandı; artık silinemez.',
              });
            }
          });
        }}
      />
    </Screen>
  );
}

const isSameValueConflict = (row: QueueRow) =>
  row.problemKind === 'conflict' &&
  row.existingKg !== null &&
  toGrams(row.existingKg) === toGrams(row.kg);

/** "Anladım" onayı: hangi hane, gün, sağım ve yazılan miktar gösterilir. */
export function dismissMessage(row: QueueRow): string {
  const what = `${row.memberNo} ${row.displayName}, ${formatTurkeyDate(row.collectionDate)} ${sessionLabel(row.session)}, ${formatKg(row.kg)}.`;
  if (row.maybeWritten) {
    return `${what} Sisteme yazılmış olabilir; muhasebeye kontrol ettirin. Muhasebeye söylediniz mi?`;
  }
  return `${what} Bu miktar sisteme girilmedi. Muhasebeye söylediniz mi?`;
}

function ProblemCard({
  row,
  canGoCorrect,
  onDismiss,
  onRetry,
  onCorrect,
}: {
  row: QueueRow;
  canGoCorrect: boolean;
  onDismiss: () => void;
  onRetry: () => void;
  onCorrect: () => void;
}) {
  const conflict = row.problemKind === 'conflict';
  const same = conflict && row.existingKg !== null && toGrams(row.existingKg) === toGrams(row.kg);
  return (
    <InfoCard title={`${row.memberNo} · ${row.displayName}`}>
      <Text variant="bodyLarge">{`${formatTurkeyDate(row.collectionDate)} · ${sessionLabel(row.session)}`}</Text>
      <Tag tone="bad">Sorunlu</Tag>
      <Text variant="titleMedium">{`Sizin yazdığınız: ${formatKg(row.kg)}`}</Text>
      {conflict ? (
        <>
          <Text variant="titleMedium">
            {row.existingKg !== null
              ? `Sistemdeki: ${formatKg(row.existingKg)}`
              : 'Sistemde bu sağım için başka bir kayıt var.'}
          </Text>
          <Text variant="bodyLarge">
            {same
              ? 'Sistemde aynı değer kayıtlı. Yapmanız gereken bir şey yok.'
              : 'Sistemdeki değer geçerli kaldı. Değer farklıysa muhasebeye başvurun.'}
          </Text>
          {!same && row.existingRecordedByMe && row.existingRecordId && (
            <BigButton mode="outlined" disabled={!canGoCorrect} onPress={onCorrect}>
              Düzeltmeye git
            </BigButton>
          )}
          {!same && row.existingRecordedByMe && !canGoCorrect && (
            <Text variant="bodyMedium">Düzeltme için internet gerekir.</Text>
          )}
        </>
      ) : (
        <>
          <Text variant="bodyLarge">{row.lastErrorMessage ?? 'Kayıt gönderilemedi.'}</Text>
          {row.maybeWritten && (
            <Text variant="bodyLarge">Sisteme yazılmış olabilir; muhasebeye kontrol ettirin.</Text>
          )}
        </>
      )}
      {row.problemKind === 'unknown' && (
        <BigButton mode="outlined" onPress={onRetry}>
          Tekrar gönder
        </BigButton>
      )}
      <BigButton onPress={onDismiss}>Anladım</BigButton>
    </InfoCard>
  );
}
