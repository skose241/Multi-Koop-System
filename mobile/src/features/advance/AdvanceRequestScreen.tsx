import { zodResolver } from '@hookform/resolvers/zod';
import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { Text } from 'react-native-paper';
import { z } from 'zod';
import {
  useListAdvanceRequests,
  useRequestAdvance,
} from '../../api/generated/endpoints/avans/avans';
import { useGetHouseholdBalance } from '../../api/generated/endpoints/cari-hesap/cari-hesap';
import { useAuth } from '../../auth/AuthContext';
import { BalanceText, balanceLabel } from '../../components/BalanceText';
import { BigButton } from '../../components/BigButton';
import { FormTextField } from '../../components/FormTextField';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { ErrorBox, Loading } from '../../components/QueryBoundary';
import { Row } from '../../components/Section';
import { Screen } from '../../components/Screen';
import { useNotice } from '../../components/useNotice';
import { formatMoney } from '../../lib/format';
import { invalidateByPrefix } from '../../lib/invalidate';
import { ADVANCE_LIMITS, parseMoneyInput } from '../../lib/money';
import { pendingIds } from '../../lib/pendingIds';
import { useOffline } from '../../offline/OfflineContext';
import type { AppStackParamList } from '../../navigation/types';
import { useSubmitGuard } from '../auth/useSubmitGuard';
import { balanceCardModel } from '../home/HomeScreen';
import { periodText } from '../ledger/LedgerScreen';
import { AdvanceCard } from './AdvanceCard';
import { describeAdvanceError, isClientIdConflict, isUncertain } from './advanceErrors';
import { advanceStatusText, isOpenAdvance } from './advanceLabels';
import { ADVANCE_PREFIX, LEDGER_PREFIX, openAdvanceParams } from './advanceQueries';

type Props = NativeStackScreenProps<AppStackParamList, 'AdvanceRequest'>;

const SCOPE = 'advance-request';

export const ADVANCE_NOTE = 'Avans, ödendiğinde hesabınıza borç yazılır.';

const formSchema = z.object({
  amount: z.string().superRefine((value, ctx) => {
    const parsed = parseMoneyInput(value, ADVANCE_LIMITS);
    if (!parsed.ok) ctx.addIssue({ code: 'custom', message: parsed.error });
  }),
  note: z.string().max(300, 'Not en fazla 300 karakter olabilir.'),
});
type FormValues = z.infer<typeof formSchema>;

export default function AdvanceRequestScreen({ navigation }: Props) {
  const { me, hasPermission } = useAuth();
  const householdId = me?.householdId ?? null;
  const allowed = householdId !== null && hasPermission('Advance.Request.Own');

  if (!allowed) {
    return (
      <Screen>
        <Notice kind="info">
          {householdId === null
            ? 'Hesabınıza bağlı bir hane yok.'
            : 'Bu hesapla avans talep edilemez.'}
        </Notice>
      </Screen>
    );
  }
  return <RequestFlow householdId={householdId} navigation={navigation} />;
}

function RequestFlow({
  householdId,
  navigation,
}: {
  householdId: string;
  navigation: Props['navigation'];
}) {
  const { me, hasPermission } = useAuth();
  const userId = me?.userId ?? '';
  const { online } = useOffline();
  const client = useQueryClient();
  const open = useListAdvanceRequests(openAdvanceParams(householdId), {
    query: { staleTime: 0, refetchOnMount: 'always' },
  });
  const request = useRequestAdvance();
  const guard = useSubmitGuard();
  const [stage, setStage] = useState<'form' | 'summary'>('form');
  const [error, setError, tick] = useNotice<string>();
  const { control, handleSubmit, getValues } = useForm<FormValues>({
    resolver: zodResolver(formSchema),
    defaultValues: { amount: '', note: '' },
  });

  const toSummary = handleSubmit(() => {
    setError(null);
    setStage('summary');
  });

  const openRequest = open.data?.data.items[0];

  const send = () =>
    guard(async () => {
      setError(null);
      // İnternet yoksa istek hiç çıkmaz: "gönderilmiş olabilir" denmez, gönderilmez.
      if (!online) {
        setError('İnternet yok. Talep gönderilmedi. Bağlantı gelince tekrar deneyin.');
        return;
      }
      const values = getValues();
      const parsed = parseMoneyInput(values.amount, ADVANCE_LIMITS);
      if (!parsed.ok) {
        setStage('form');
        return;
      }
      const note = values.note.trim() === '' ? null : values.note.trim();
      // Sunucu aynı kimlik + aynı hane/tutarı "aynı talep" sayar. Sonucu belirsiz kalmış önceki gönderimin kimliği
      // (ekrandan çıkıp dönülse de) varsa o kullanılır; tutar değişirse yeni kimlik.
      const fingerprint = `${householdId}|${parsed.cents}`;
      const clientId = pendingIds.getOrCreate(userId, SCOPE, fingerprint);
      try {
        const result = await request.mutateAsync({
          data: { clientId, householdId, amount: parsed.value, note },
        });
        pendingIds.delete(userId, SCOPE, fingerprint);
        await Promise.all([
          invalidateByPrefix(client, ADVANCE_PREFIX),
          invalidateByPrefix(client, LEDGER_PREFIX),
        ]);
        const { request: saved, alreadyExisted } = result.data;
        if (alreadyExisted && !isOpenAdvance(saved)) {
          // Yanıtı kaybolan ÖNCEKİ talep bu arada sonuçlanmış: yeni talep açılmadı, başarı gibi gösterilmez.
          setError(
            `Yeni talep AÇILMADI: aynı tutardaki önceki talebiniz zaten sonuçlanmış (${advanceStatusText(saved)}). Yeni bir avans istiyorsanız "Talebi gönder"e tekrar basın.`,
          );
          return;
        }
        navigation.replace('MyAdvances');
      } catch (e) {
        if (isUncertain(e)) {
          setError(
            'Bağlantı koptu. Talebiniz gönderilmiş olabilir. Aynı bilgilerle "Talebi gönder"e tekrar basmak güvenlidir; ikinci talep açılmaz. İsterseniz "Avans taleplerim"e bakın.',
          );
        } else {
          if (isClientIdConflict(e)) pendingIds.delete(userId, SCOPE, fingerprint);
          setError(describeAdvanceError(e));
          void invalidateByPrefix(client, ADVANCE_PREFIX);
        }
      }
    });

  if (open.data === undefined) {
    return (
      <Screen>
        {open.isError ? (
          <ErrorBox error={open.error} onRetry={() => void open.refetch()} />
        ) : (
          <Loading />
        )}
      </Screen>
    );
  }

  if (openRequest) {
    const expired = openRequest.status === 'Approved' && openRequest.isExpiredNow;
    return (
      <Screen scrollToTopKey={tick}>
        {error && <Notice kind="error">{error}</Notice>}
        <Text variant="titleLarge" accessibilityRole="header">
          Açık talebiniz var
        </Text>
        <Notice kind="info">
          {expired
            ? 'Onaylı avansınızın süresi doldu. İsterseniz aşağıdan iptal edip yeniden talep edebilirsiniz.'
            : 'Aynı anda yalnızca bir avans talebi olabilir. Yeni talep için bu talebin sonuçlanmasını bekleyin ya da iptal edin.'}
        </Notice>
        <AdvanceCard advance={openRequest} />
        <BigButton mode="outlined" onPress={() => navigation.navigate('MyAdvances')}>
          Tüm taleplerim
        </BigButton>
      </Screen>
    );
  }

  const values = getValues();
  const parsedNow = parseMoneyInput(values.amount, ADVANCE_LIMITS);

  return (
    <Screen scrollToTopKey={tick}>
      {error && <Notice kind="error">{error}</Notice>}
      <Text variant="titleLarge" accessibilityRole="header">
        Avans iste
      </Text>
      {hasPermission('Ledger.View.Own') && <CurrentBalance householdId={householdId} />}
      <Notice kind="info">{ADVANCE_NOTE}</Notice>
      {stage === 'form' ? (
        <>
          <FormTextField
            control={control}
            name="amount"
            label="Tutar (₺)"
            keyboardType="decimal-pad"
            maxLength={14}
          />
          <FormTextField control={control} name="note" label="Not (isteğe bağlı)" maxLength={300} />
          <BigButton onPress={() => void toSummary()}>Devam</BigButton>
          <BigButton mode="outlined" onPress={() => navigation.navigate('MyAdvances')}>
            Avans taleplerim
          </BigButton>
        </>
      ) : (
        <InfoCard title="Talep özeti">
          <Row label="Tutar" strong>
            {parsedNow.ok ? formatMoney(parsedNow.value) : '-'}
          </Row>
          {values.note.trim() !== '' && <Row label="Not">{values.note.trim()}</Row>}
          <Text variant="bodyLarge">
            Talebiniz önce kooperatifin onayına gider. Onaylanırsa parayı kasadan alırsınız.
          </Text>
          <BigButton loading={request.isPending} onPress={() => void send()}>
            Talebi gönder
          </BigButton>
          <BigButton mode="outlined" disabled={request.isPending} onPress={() => setStage('form')}>
            Düzelt
          </BigButton>
        </InfoCard>
      )}
    </Screen>
  );
}

/** Güncel bakiye: ana sayfadaki bakiye kartıyla aynı mantık (`balanceCardModel`). */
function CurrentBalance({ householdId }: { householdId: string }) {
  const query = useGetHouseholdBalance(householdId);
  const d = query.data?.data;
  if (!d) return null; // bakiye gelmese de talep verilebilir; bilgi eksik kalırsa form engellenmez
  const { main, openBalance } = balanceCardModel(d);
  if (!main) return null;
  return (
    <InfoCard
      title={main.kind === 'last' ? 'Son dönem bakiyeniz' : 'Güncel bakiyeniz'}
      accessibilityLabel={`Güncel bakiye. ${periodText(main.period)}. ${balanceLabel(main.balance)}`}
    >
      <Text variant="bodyMedium">{periodText(main.period)}</Text>
      <BalanceText value={main.balance} />
      {openBalance && (
        <Text variant="bodyMedium">
          {`Önceki dönem (${periodText(openBalance.period)}) henüz kapanmadı: ${balanceLabel(openBalance.summary.closingBalance)}. Bu tutar yukarıdaki bakiyeye dahil değildir.`}
        </Text>
      )}
    </InfoCard>
  );
}
