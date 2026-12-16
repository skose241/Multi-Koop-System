import { useInfiniteQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { StyleSheet, View } from 'react-native';
import { Text } from 'react-native-paper';
import {
  getListCreditSalesQueryKey,
  listCreditSales,
  useCancelCreditSale,
} from '../../api/generated/endpoints/alışveriş/alışveriş';
import type { CreditSaleDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { InfiniteList } from '../../components/InfiniteList';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { OutcomeDialog, type Outcome } from '../../components/OutcomeDialog';
import { OfflineNotice } from '../../components/OnlineGate';
import { ReasonDialog } from '../../components/ReasonDialog';
import { Screen } from '../../components/Screen';
import { Tag } from '../../components/Tag';
import { formatMoney } from '../../lib/format';
import { invalidateByPrefix } from '../../lib/invalidate';
import { centsToDecimal, sumCents } from '../../lib/money';
import { addDays, formatTurkeyDate, turkeyDayOf } from '../../lib/turkeyTime';
import { useTurkeyToday } from '../../lib/useTurkeyToday';
import { useOffline } from '../../offline/OfflineContext';
import { LEDGER_PREFIX, SHOP_PREFIX } from '../advance/advanceQueries';
import { isUncertain } from '../advance/advanceErrors';
import { useSubmitGuard } from '../auth/useSubmitGuard';
import { mergePages, nextPageParam } from '../shared/paging';
import { MAX_SALE_BACKDATE_DAYS } from './saleDates';
import { canListCreditSales } from './CreditSaleScreen';
import { describeShopError } from './shopErrors';

/** Bir sayfa taranırken en çok kaç sayfa çekilir (3 günlük tüm kasiyerlerin satışı; sınır koruma amaçlıdır). */
export const MAX_PAGES = 20;

const OFFLINE_ACTION = 'İnternet yok, işlem yapılmadı. Bağlantı gelince tekrar deneyin.';

/**
 * Kasiyerin BUGÜN girdiği satışlar. Sunucu listesi tüm kasiyerlerin satışlarını döndürür ve "benim" süzgeci yoktur; bu
 * yüzden kişinin kendi kayıtları (`createdByUserId`) istemcide süzülür. Bugün girilmiş ama geçmiş tarihli satış da
 * görünür (iptal penceresi satışın girildiği gündür). Yalnızca `Credit.Sale.CreateAnyDate` izni olan liste ucuna
 * giremez; bu durumda liste hiç istenmez.
 */
export default function CreditSalesTodayScreen() {
  const { hasPermission } = useAuth();
  if (!canListCreditSales(hasPermission)) {
    return (
      <Screen>
        <Notice kind="info">Bu hesapla satış listesi görüntülenemez.</Notice>
      </Screen>
    );
  }
  return <SalesList />;
}

function SalesList() {
  const { me } = useAuth();
  const client = useQueryClient();
  const { online } = useOffline();
  const today = useTurkeyToday();
  const cancel = useCancelCreditSale();
  const guard = useSubmitGuard();
  const [asking, setAsking] = useState<CreditSaleDto | null>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);

  // Girilen satışın tarihi bugünden en çok 2 gün geride olabilir; "bugün girilenler" bu aralıkta aranır.
  const base = {
    from: addDays(today, -MAX_SALE_BACKDATE_DAYS),
    to: today,
    includeCancelled: true,
    pageSize: 50,
  };
  const query = useInfiniteQuery({
    queryKey: [...getListCreditSalesQueryKey(base), 'infinite'],
    initialPageParam: 1,
    staleTime: 0,
    refetchOnMount: 'always',
    queryFn: async ({ pageParam }) =>
      (await listCreditSales({ ...base, page: pageParam })).data.page,
    getNextPageParam: (last, all) =>
      all.length < MAX_PAGES ? nextPageParam(last, all) : undefined,
  });
  // Süzgeç istemcide olduğu için sayfalar bitene kadar çekilir (sayfa başına az kayıt "boş liste" gibi görünmesin).
  useEffect(() => {
    // Süren yenileme (aşağı çekme, iptal sonrası tazeleme) varken sayfa istenmez; istense de yenilemeyi iptal etmez.
    if (
      query.hasNextPage &&
      !query.isFetchingNextPage &&
      !query.isFetchNextPageError &&
      !query.isRefetching
    ) {
      void query.fetchNextPage({ cancelRefetch: false });
    }
  }, [query]);

  const mine = mergePages(query.data?.pages, (s) => s.id).filter(
    (s) => s.createdByUserId === me?.userId && turkeyDayOf(s.createdAt) === today,
  );
  // Sayfa sınırına takıldıysa listenin sonuna gelinmemiştir: toplam eksik olabilir, tam gibi yazılmaz.
  const pages = query.data?.pages ?? [];
  const truncated =
    pages.length >= MAX_PAGES && nextPageParam(pages[pages.length - 1]!, pages) !== undefined;
  const active = mine.filter((s) => !s.isCancelled);
  const total = centsToDecimal(sumCents(active.map((s) => s.amount)));

  const runCancel = (sale: CreditSaleDto, reason: string) =>
    guard(async () => {
      if (!online) return; // pencere açık kalır ve söyler (bkz. ReasonDialog notice)
      setAsking(null);
      try {
        await cancel.mutateAsync({ id: sale.id, data: { reason } });
        setOutcome({
          title: 'Satış iptal edildi',
          message: `${sale.householdName} (üye no ${sale.memberNo}), ${formatMoney(sale.amount)}. Hanenin hesabına ters kayıt yazıldı.`,
        });
        await Promise.all([
          invalidateByPrefix(client, SHOP_PREFIX),
          invalidateByPrefix(client, LEDGER_PREFIX),
        ]);
      } catch (e) {
        setOutcome({
          title: isUncertain(e) ? 'Sonuç belirsiz' : 'Satış iptal edilemedi',
          message: isUncertain(e)
            ? 'Bağlantı koptu. İptal edilmiş olabilir; liste yenileniyor. Satış hâlâ iptal edilmemişse tekrar deneyin.'
            : describeShopError(e),
        });
        // İptal yarışı (başka yerden iptal) ve ağ kopması: liste sunucudaki duruma getirilir.
        void invalidateByPrefix(client, SHOP_PREFIX);
      }
    });

  return (
    <>
      <InfiniteList<CreditSaleDto>
        query={query}
        items={mine}
        keyExtractor={(s) => s.id}
        emptyText="Bugün girdiğiniz veresiye satış yok."
        header={
          <View style={styles.gap}>
            <OfflineNotice online={online} />
            <Text variant="titleLarge" accessibilityRole="header">
              Bugünkü satışlarım
            </Text>
            {truncated && (
              <Notice kind="error">
                Liste çok uzun; tamamı yüklenemedi. Aşağıdaki satışlar ve toplam eksik olabilir.
              </Notice>
            )}
            {query.data !== undefined && !query.hasNextPage && !truncated && (
              <Text variant="bodyLarge">
                {`${active.length} satış, toplam ${formatMoney(total)}`}
              </Text>
            )}
          </View>
        }
        renderItem={(s) => (
          <SaleCard
            sale={s}
            online={online}
            busy={cancel.isPending}
            onCancel={() => setAsking(s)}
          />
        )}
      />
      <OutcomeDialog outcome={outcome} onClose={() => setOutcome(null)} />
      <ReasonDialog
        visible={asking !== null}
        title="Satış iptal edilsin mi?"
        message={
          asking
            ? `${asking.householdName} (üye no ${asking.memberNo}), ${formatMoney(asking.amount)}. İptal edilince hanenin hesabına ters kayıt yazılır. Gerekçeyi yazın.`
            : ''
        }
        confirmLabel="Satışı iptal et"
        notice={online ? null : OFFLINE_ACTION}
        onConfirm={(reason) => {
          if (!online) return;
          if (asking) void runCancel(asking, reason);
        }}
        onCancel={() => setAsking(null)}
      />
    </>
  );
}

function SaleCard({
  sale: s,
  online,
  busy,
  onCancel,
}: {
  sale: CreditSaleDto;
  online: boolean;
  busy: boolean;
  onCancel: () => void;
}) {
  const amount = formatMoney(s.amount);
  return (
    <InfoCard
      accessibilityLabel={`${s.isCancelled ? 'İptal edildi. ' : ''}${s.householdName}, üye no ${s.memberNo}. ${amount}.${s.receiptNo ? ` Fiş no ${s.receiptNo}.` : ''}`}
      footer={
        s.canCancel && !s.isCancelled ? (
          <BigButton
            mode="outlined"
            disabled={!online || busy}
            accessibilityLabel={`İptal et: ${s.householdName}, ${amount}`}
            onPress={onCancel}
          >
            Satışı iptal et
          </BigButton>
        ) : undefined
      }
    >
      {s.isCancelled && <Tag tone="bad">İptal edildi</Tag>}
      <Text variant="titleMedium">{s.householdName}</Text>
      <Text variant="bodyMedium">{`Üye no: ${s.memberNo}`}</Text>
      <Text variant="headlineSmall" style={styles.amount}>
        {amount}
      </Text>
      {s.receiptNo && <Text variant="bodyMedium">{`Fiş no: ${s.receiptNo}`}</Text>}
      {s.description && <Text variant="bodyMedium">{s.description}</Text>}
      <Text variant="bodyMedium">{`Satış tarihi: ${formatTurkeyDate(s.saleDate)}`}</Text>
      {s.isCancelled && s.cancelReason && (
        <Text variant="bodyMedium">{`İptal gerekçesi: ${s.cancelReason}`}</Text>
      )}
    </InfoCard>
  );
}

const styles = StyleSheet.create({
  gap: { gap: 12 },
  amount: { fontWeight: '700' },
});
