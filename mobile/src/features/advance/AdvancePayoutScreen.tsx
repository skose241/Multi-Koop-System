import { useInfiniteQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { StyleSheet, View } from 'react-native';
import { Text } from 'react-native-paper';
import {
  getListAdvanceRequestsQueryKey,
  listAdvanceRequests,
  usePayAdvance,
} from '../../api/generated/endpoints/avans/avans';
import { useGetCurrentCashDay } from '../../api/generated/endpoints/kasa/kasa';
import { ApiError } from '../../api/errors';
import type { AdvanceRequestDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { InfiniteList } from '../../components/InfiniteList';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { OfflineNotice } from '../../components/OnlineGate';
import { OutcomeDialog, type Outcome } from '../../components/OutcomeDialog';
import { Screen } from '../../components/Screen';
import { Tag } from '../../components/Tag';
import { formatMoney } from '../../lib/format';
import { invalidateByPrefix } from '../../lib/invalidate';
import { amountToCents, centsToDecimal } from '../../lib/money';
import { useKeyedRequestIds } from '../../lib/useClientRequestId';
import { useOffline } from '../../offline/OfflineContext';
import { PAGE_SIZE, mergePages, nextPageParam } from '../shared/paging';
import { useSubmitGuard } from '../auth/useSubmitGuard';
import { lastPayableDayText } from './advanceDates';
import { describeAdvanceError, isStateError, isUncertain } from './advanceErrors';
import { ADVANCE_PREFIX, CASH_PREFIX, LEDGER_PREFIX } from './advanceQueries';
import { cashBlockReason, cashStatus, isInsufficient, type CashStatus } from './cashStatus';

/** Kasadan ödeme için gereken izinlerden biri varsa kasa durumu sorgulanır (`/api/cash/current` bunlardan birini ister). */
const OFFLINE_ACTION = 'İnternet yok, işlem yapılmadı. Bağlantı gelince tekrar deneyin.';

const CASH_VIEW_PERMISSIONS = ['Cash.Report.View', 'Cash.Day.Manage', 'Cash.Movement.Create'];

/** Kasiyer: onaylı avans listesi ve "Nakit verildi" ile ödeme. İnternetsiz çalışmaz; kuyruğa kayıt alınmaz. */
export default function AdvancePayoutScreen() {
  const { hasPermission } = useAuth();
  if (!hasPermission('Advance.Payout')) {
    return (
      <Screen>
        <Notice kind="info">Bu hesapla avans ödemesi yapılamaz.</Notice>
      </Screen>
    );
  }
  return <PayoutList />;
}

function PayoutList() {
  const { hasPermission } = useAuth();
  const client = useQueryClient();
  const { today, online } = useOffline();
  const pay = usePayAdvance();
  const guard = useSubmitGuard();
  const ids = useKeyedRequestIds();
  const [confirming, setConfirming] = useState<AdvanceRequestDto | null>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);

  const base = { status: 'Approved' as const, pageSize: PAGE_SIZE };
  const query = useInfiniteQuery({
    queryKey: [...getListAdvanceRequestsQueryKey(base), 'infinite'],
    initialPageParam: 1,
    staleTime: 0,
    refetchOnMount: 'always',
    queryFn: async ({ pageParam }) =>
      (await listAdvanceRequests({ ...base, page: pageParam })).data,
    getNextPageParam: (last, all) => nextPageParam(last, all),
  });
  const canSeeCash = CASH_VIEW_PERMISSIONS.some(hasPermission);
  const cash = useGetCurrentCashDay({
    query: { enabled: canSeeCash, staleTime: 0, refetchOnMount: 'always' },
  });
  // Kasa yenilemesi başarısızsa eski (kapalı/bayat) bilgi ödemeyi sonsuza dek kilitlemesin: durum bilinmiyor sayılır
  // ve ödeme sunucunun denetimine bırakılır.
  const status: CashStatus = cash.isError
    ? { kind: 'unknown' }
    : cashStatus(cash.data?.data, today);
  const blocked = cashBlockReason(status);

  const items = mergePages(query.data?.pages, (x) => x.id);
  // Kasa kapalı/bayat/yetersizken (ya da durumu alınamadıysa) kasiyer web panelinde düzeltip buradan yeniden bakar.
  const showRecheck =
    canSeeCash &&
    (status.kind === 'closed' ||
      status.kind === 'stale' ||
      cash.isError ||
      items.some((a) => isInsufficient(status, amountToCents(a.amount))));
  const total = Number(query.data?.pages[0]?.totalCount ?? 0);

  const refresh = () =>
    Promise.all([
      invalidateByPrefix(client, ADVANCE_PREFIX),
      invalidateByPrefix(client, CASH_PREFIX),
      invalidateByPrefix(client, LEDGER_PREFIX),
    ]);

  const run = (a: AdvanceRequestDto) =>
    guard(async () => {
      if (!online) return; // pencere açık kalır ve söyler (bkz. ConfirmDialog notice)
      setConfirming(null);
      const key = `pay:${a.id}`;
      const who = `${a.householdName} (üye no ${a.memberNo})`;
      try {
        // Kimlik avans başına sabittir: ağ hatasından sonra aynı ödeme tekrar gönderilirse sunucu ikinci kez yazmaz.
        const result = await pay.mutateAsync({
          id: a.id,
          data: { clientRequestId: ids.get(key) },
        });
        ids.renew(key);
        const expected = formatMoney(result.data.expectedCashAfter);
        setOutcome({
          title: 'Ödeme kaydedildi',
          message: result.data.alreadyExisted
            ? `${who} için ${formatMoney(a.amount)} ödemesi daha önce zaten kaydedilmişti; ikinci kez yazılmadı.`
            : `${who} için ${formatMoney(a.amount)} ödemesi kaydedildi. Kasada beklenen nakit: ${expected}.`,
        });
        await refresh();
      } catch (e) {
        if (e instanceof ApiError && e.code === 'client_id_conflict') ids.renew(key);
        if (isUncertain(e)) {
          setOutcome({
            title: 'Sonuç belirsiz',
            message: `Bağlantı koptu; ${who} için ${formatMoney(a.amount)} ödemesi kaydedilmiş olabilir. Liste yenileniyor: avans listeden kalkmışsa ödeme kaydedilmiştir. Hâlâ listedeyse "Nakit verildi"ye tekrar basmak güvenlidir; ikinci kez ödenmez.`,
          });
          void refresh();
          return;
        }
        setOutcome({ title: 'Ödeme yapılamadı', message: describeAdvanceError(e) });
        // 409'da avans başka yerden ödenmiş/iptal edilmiş ya da kasa durumu değişmiş olabilir.
        if (isStateError(e)) void refresh();
      }
    });

  return (
    <>
      <InfiniteList<AdvanceRequestDto>
        query={query}
        items={items}
        keyExtractor={(a) => a.id}
        emptyText="Ödenmeyi bekleyen onaylı avans yok."
        onRefresh={() => Promise.all([query.refetch(), canSeeCash ? cash.refetch() : null])}
        header={
          <View style={styles.gap}>
            <OfflineNotice online={online} />
            <Text variant="titleLarge" accessibilityRole="header">
              Avans ödemesi
            </Text>
            {canSeeCash && (
              <View style={styles.gap}>
                <CashCard status={status} loading={cash.isPending} failed={cash.isError} />
                {showRecheck && (
                  <BigButton
                    mode="outlined"
                    loading={cash.isFetching}
                    onPress={() => void cash.refetch()}
                  >
                    Kasayı yeniden kontrol et
                  </BigButton>
                )}
              </View>
            )}
            {query.data !== undefined && (
              <Text variant="bodyLarge">
                {total > 0 ? `${total} avans ödenmeyi bekliyor.` : 'Ödenmeyi bekleyen avans yok.'}
              </Text>
            )}
          </View>
        }
        renderItem={(a) => (
          <PayoutCard
            advance={a}
            status={status}
            blocked={blocked !== null}
            online={online}
            busy={pay.isPending}
            onPay={() => setConfirming(a)}
          />
        )}
      />
      <ConfirmDialog
        visible={confirming !== null}
        title="Nakit verildi mi?"
        message={
          confirming
            ? `${confirming.householdName}, üye no ${confirming.memberNo}\n${formatMoney(confirming.amount)} nakit teslim edildiyse onaylayın. Bu tutar kasadan çıkış olarak yazılır ve hanenin hesabına borç işlenir.`
            : ''
        }
        notice={online ? null : OFFLINE_ACTION}
        confirmLabel="Nakit verildi"
        cancelLabel="Vazgeç"
        onConfirm={() => {
          if (!online) return;
          if (confirming) void run(confirming);
        }}
        onCancel={() => setConfirming(null)}
      />
      <OutcomeDialog outcome={outcome} onClose={() => setOutcome(null)} />
    </>
  );
}

function CashCard({
  status,
  loading,
  failed,
}: {
  status: CashStatus;
  loading: boolean;
  failed: boolean;
}) {
  if (status.kind === 'unknown') {
    if (loading) return null;
    return failed ? (
      <Notice kind="info">
        Kasanın durumu alınamadı. Ödeme yine de denenebilir; kasa uygun değilse sunucu söyler.
      </Notice>
    ) : null;
  }
  const reason = cashBlockReason(status);
  if (reason) return <Notice kind="error">{reason}</Notice>;
  const expected =
    status.kind === 'open' && status.expectedCents !== null
      ? formatMoney(centsToDecimal(status.expectedCents))
      : '-';
  return (
    <InfoCard title="Kasa açık" accessibilityLabel={`Kasa açık. Beklenen nakit ${expected}`}>
      <Text variant="bodyLarge">{`Kasada beklenen nakit: ${expected}`}</Text>
    </InfoCard>
  );
}

function PayoutCard({
  advance: a,
  status,
  blocked,
  online,
  busy,
  onPay,
}: {
  advance: AdvanceRequestDto;
  status: CashStatus;
  blocked: boolean;
  online: boolean;
  busy: boolean;
  onPay: () => void;
}) {
  const amount = formatMoney(a.amount);
  const lastDay = lastPayableDayText(a.expiresAt);
  const expired = a.isExpiredNow;
  const insufficient = isInsufficient(status, amountToCents(a.amount));
  const canPay = a.canPay && !expired;
  return (
    <InfoCard
      accessibilityLabel={`${a.householdName}, üye no ${a.memberNo}. ${amount}.${lastDay ? ` Son ödeme günü ${lastDay}.` : ''}${expired ? ' Süresi doldu.' : ''}`}
      footer={
        canPay ? (
          <View style={styles.gap}>
            {insufficient && (
              <Notice kind="error">
                Kasadaki nakit bu avans için yetmiyor. Önce kasaya giriş hareketi yapın. Kasa
                işlemleri web panelinden yapılır.
              </Notice>
            )}
            <BigButton
              disabled={!online || blocked || insufficient || busy}
              accessibilityLabel={`Öde: ${a.householdName}, üye no ${a.memberNo}, ${amount}`}
              onPress={onPay}
            >
              Öde
            </BigButton>
          </View>
        ) : undefined
      }
    >
      <Text variant="titleMedium">{a.householdName}</Text>
      <Text variant="bodyMedium">{`Üye no: ${a.memberNo}`}</Text>
      <Text variant="headlineSmall" style={styles.amount}>
        {amount}
      </Text>
      {expired ? (
        <>
          <Tag tone="bad">Süresi doldu</Tag>
          <Text variant="bodyMedium">Bu avans ödenemez; çiftçi yeniden talep etmelidir.</Text>
        </>
      ) : (
        lastDay && <Text variant="bodyMedium">{`Son ödeme günü: ${lastDay}`}</Text>
      )}
    </InfoCard>
  );
}

const styles = StyleSheet.create({
  gap: { gap: 12 },
  amount: { fontWeight: '700' },
});
