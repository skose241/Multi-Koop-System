import { useInfiniteQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { StyleSheet, View } from 'react-native';
import { Text } from 'react-native-paper';
import {
  getGetHouseholdStatementQueryKey,
  getHouseholdStatement,
  useGetHouseholdBalance,
} from '../../api/generated/endpoints/cari-hesap/cari-hesap';
import type {
  BalanceSummaryDto,
  LedgerEntryDto,
  PeriodDto,
  StatementDto,
} from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import {
  BalanceText,
  deductionMoney,
  signedMoney,
  signedMoneyText,
  balanceLabel,
} from '../../components/BalanceText';
import { BigButton } from '../../components/BigButton';
import { InfiniteList } from '../../components/InfiniteList';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { Row } from '../../components/Section';
import { Screen } from '../../components/Screen';
import { Tag } from '../../components/Tag';
import { formatMoney, formatQuantity, formatUnitPrice } from '../../lib/format';
import { ledgerUnitLabel, paymentMethodLabel } from '../../lib/labels';
import { formatTurkeyDate } from '../../lib/turkeyTime';
import { PAGE_SIZE, mergePages, nextPageParam } from '../shared/paging';

export const DOCUMENT_NOTE = 'Bu belge fatura değil, işlem dökümüdür.';

export const periodText = (p: Pick<PeriodDto, 'startDate' | 'endDate'>) =>
  `${formatTurkeyDate(p.startDate)} - ${formatTurkeyDate(p.endDate)}`;

/**
 * Kaynak süzgeci: dökümün `source` parametresi (sunucudaki kaynak modül adları; geçersiz değer 400 verir).
 * "Tümü" parametre göndermez.
 */
export const SOURCE_FILTERS = [
  { value: undefined, label: 'Tümü', empty: 'Bu dönemde kayıt yok.' },
  { value: 'Shop', label: 'Alışveriş', empty: 'Bu dönemde alışveriş kaydı yok.' },
  { value: 'Advance', label: 'Avans', empty: 'Bu dönemde avans kaydı yok.' },
  { value: 'Milk', label: 'Süt', empty: 'Bu dönemde süt kaydı yok.' },
] as const;
export type SourceFilter = (typeof SOURCE_FILTERS)[number]['value'];

/** Hane cari dökümü, sayfalı (sonsuz kaydırma). Yalnızca generated `getHouseholdStatement` ve anahtarı kullanılır. */
function useStatement(
  householdId: string,
  periodId: string | undefined,
  source: SourceFilter,
  ready: boolean,
) {
  // En yeni kayıt üstte: çiftçi son günü görmek için kaydırmak zorunda kalmaz.
  const base = {
    pageSize: PAGE_SIZE,
    newestFirst: true,
    ...(periodId ? { periodId } : {}),
    ...(source ? { source } : {}),
  };
  return useInfiniteQuery({
    queryKey: [...getGetHouseholdStatementQueryKey(householdId, base), 'infinite'],
    enabled: householdId !== '' && ready,
    initialPageParam: 1,
    queryFn: async ({ pageParam }) =>
      (await getHouseholdStatement(householdId, { ...base, page: pageParam })).data,
    getNextPageParam: (last, all) =>
      nextPageParam(
        last.entries,
        all.map((p) => p.entries),
      ),
  });
}

export default function LedgerScreen() {
  const { me } = useAuth();
  const householdId = me?.householdId ?? '';
  const [periodId, setPeriodId] = useState<string | undefined>(undefined);
  const [showPeriods, setShowPeriods] = useState(false);
  const [source, setSource] = useState<SourceFilter>(undefined);
  // Son gelen döküm: süzgeç değişirken yeni sonuç gelene kadar dönem başlığı/özeti bundan gösterilir (satırlar DEĞİL).
  const [kept, setKept] = useState<StatementDto | undefined>(undefined);
  const overview = useGetHouseholdBalance(householdId, { query: { enabled: householdId !== '' } });
  const o = overview.data?.data;
  // Şimdiki dönem yoksa (henüz oluşmamış) en son dönem açılır; sunucudaki varsayılan "şimdiki dönem" boş olurdu.
  const effectiveId = periodId ?? (o && !o.currentPeriod ? o.previous[0]?.period.id : undefined);
  // Özet gelmeden hangi dönemin açılacağı bilinmez; özet hata verirse sunucunun varsayılan dönemi açılır.
  const statement = useStatement(
    householdId,
    effectiveId,
    source,
    o !== undefined || overview.isError,
  );

  if (!me?.householdId) {
    return (
      <Screen>
        <Notice kind="info">Hesabınıza bağlı bir hane yok.</Notice>
      </Screen>
    );
  }

  const first = statement.data?.pages[0];
  if (first && first !== kept) setKept(first);
  // Gösterilecek dönem: açık olan dönem. Eski dönemin özeti yeni dönemin diye GÖSTERİLMEZ; yalnızca aynı dönemin
  // (süzgeç değişimi) son özeti yeni sonuç gelene kadar tutulur. Özet süzgeçten bağımsızdır, bu yüzden doğrudur.
  const targetId = effectiveId ?? o?.currentPeriod?.id;
  const shown =
    first ?? (kept && targetId !== undefined && kept.period?.id === targetId ? kept : undefined);
  const items = mergePages(
    statement.data?.pages.map((p) => p.entries),
    (x) => x.id,
  );
  // Dönemler: şimdiki + önceki (balance.previous). /api/settlement çiftçiye kapalıdır, kullanılmaz.
  const periods: { period: PeriodDto; summary: BalanceSummaryDto | null; isCurrent: boolean }[] = o
    ? [
        ...(o.currentPeriod
          ? [{ period: o.currentPeriod, summary: o.current, isCurrent: true }]
          : []),
        ...o.previous.map((p) => ({ period: p.period, summary: p.summary, isCurrent: false })),
      ]
    : [];
  const shownId = shown?.period?.id ?? effectiveId;
  const index = periods.findIndex((p) => p.period.id === shownId);

  const header = (
    <View style={styles.gap}>
      <PeriodSwitcher
        period={shown?.period ?? periods.find((p) => p.period.id === targetId)?.period ?? null}
        isCurrent={!!o?.currentPeriod && (shown?.period?.id ?? targetId) === o.currentPeriod.id}
        hasOlder={index >= 0 && index + 1 < periods.length}
        hasNewer={index > 0}
        onOlder={() => {
          const t = periods[index + 1];
          if (t) setPeriodId(t.period.id);
        }}
        onNewer={() => {
          const t = periods[index - 1];
          if (t) setPeriodId(t.isCurrent ? undefined : t.period.id);
        }}
      />
      <View style={styles.buttons} accessibilityRole="radiogroup">
        {SOURCE_FILTERS.map((f) => (
          <BigButton
            key={f.label}
            mode={f.value === source ? 'contained' : 'outlined'}
            style={styles.filter}
            accessibilityLabel={`${f.value ? `${f.label} kayıtları` : 'Tüm kayıtlar'}${f.value === source ? ', seçili' : ''}`}
            onPress={() => setSource(f.value)}
          >
            {f.label}
          </BigButton>
        ))}
      </View>
      {shown && shown.period && <Summary summary={shown.summary} />}
      {source !== undefined && shown && shown.period && (
        <Notice kind="info">
          Yukarıdaki özet süzgeçten bağımsızdır: dönemin tüm kayıtlarının toplamıdır. Aşağıdaki
          liste yalnızca seçtiğiniz kayıtları gösterir.
        </Notice>
      )}
      {periods.length > 1 && (
        <>
          <BigButton mode="outlined" onPress={() => setShowPeriods((v) => !v)}>
            {showPeriods ? 'Dönem listesini gizle' : 'Tüm dönemleri göster'}
          </BigButton>
          {showPeriods &&
            periods.map((p) => (
              <InfoCard
                key={p.period.id}
                title={`${periodText(p.period)}${p.isCurrent ? ' (şimdiki)' : ''}`}
                onPress={() => {
                  setPeriodId(p.isCurrent ? undefined : p.period.id);
                  setShowPeriods(false);
                }}
                accessibilityLabel={[
                  `Dönem ${periodText(p.period)}${p.isCurrent ? ' (şimdiki)' : ''}`,
                  p.summary && balanceLabel(p.summary.closingBalance),
                  'Açmak için dokunun',
                ]
                  .filter(Boolean)
                  .join('. ')}
              >
                {p.summary && <BalanceText value={p.summary.closingBalance} size="normal" />}
              </InfoCard>
            ))}
        </>
      )}
      <Text variant="bodyMedium" style={styles.note}>
        {DOCUMENT_NOTE}
      </Text>
    </View>
  );

  return (
    <InfiniteList<LedgerEntryDto>
      query={statement}
      items={items}
      keyExtractor={(e) => e.id}
      renderItem={(e) => <EntryCard entry={e} />}
      header={header}
      emptyText={
        first && !first.period
          ? 'Henüz dönem oluşmamış; bu hanede kayıt yok.'
          : (SOURCE_FILTERS.find((f) => f.value === source)?.empty ?? 'Bu dönemde kayıt yok.')
      }
      footerNote={
        <Text variant="bodyMedium" style={styles.note}>
          {DOCUMENT_NOTE}
        </Text>
      }
    />
  );
}

function PeriodSwitcher({
  period,
  isCurrent,
  hasOlder,
  hasNewer,
  onOlder,
  onNewer,
}: {
  period: PeriodDto | null;
  isCurrent: boolean;
  hasOlder: boolean;
  hasNewer: boolean;
  onOlder: () => void;
  onNewer: () => void;
}) {
  return (
    <View style={styles.gap}>
      <Text variant="titleLarge" accessibilityRole="header">
        {period ? `${periodText(period)}${isCurrent ? ' (şimdiki dönem)' : ''}` : 'Dönem'}
      </Text>
      {period && (
        <Text variant="bodyMedium">
          {period.status === 'Closed' ? 'Kapalı dönem' : 'Açık dönem'}
        </Text>
      )}
      <View style={styles.buttons}>
        <BigButton mode="outlined" style={styles.flex} disabled={!hasOlder} onPress={onOlder}>
          Önceki dönem
        </BigButton>
        <BigButton mode="outlined" style={styles.flex} disabled={!hasNewer} onPress={onNewer}>
          Sonraki dönem
        </BigButton>
      </View>
    </View>
  );
}

/** Dönem özeti: tüm değerler sunucudan; istemci toplama/çıkarma yapmaz. */
export function Summary({ summary }: { summary: StatementDto['summary'] }) {
  return (
    <InfoCard title="Dönem özeti">
      <Row label="Devir (önceki dönem)">{signedMoneyText(summary.carryIn)}</Row>
      <Row label="Süt alacağı">{signedMoney(summary.milkEarnings)}</Row>
      <Row label="Kesintiler">{deductionMoney(summary.deductions)}</Row>
      <Row label="Ödemeler">{deductionMoney(summary.payouts)}</Row>
      <Text variant="titleMedium">Kalan bakiye</Text>
      <BalanceText value={summary.closingBalance} />
    </InfoCard>
  );
}

/** Kalem tutarı satırı: ödemeler "Ödeme alındı", diğerleri yönüyle (Alacak/Borç) yazılır. */
export function entryAmountText(
  e: Pick<LedgerEntryDto, 'category' | 'direction' | 'signedAmount' | 'reversesEntryId'>,
): string {
  if (e.category === 'Payout') {
    const amount = formatMoney(Math.abs(Number(e.signedAmount)));
    return `${e.reversesEntryId ? 'Ödeme düzeltmesi' : 'Ödeme alındı'}: ${amount}`;
  }
  return `${e.direction === 'Credit' ? 'Alacak' : 'Borç'}: ${signedMoney(e.signedAmount)}`;
}

export function EntryCard({ entry: e }: { entry: LedgerEntryDto }) {
  const qty =
    e.quantity !== null && e.unit
      ? `${formatQuantity(e.quantity)} ${ledgerUnitLabel(e.unit)} × ${formatUnitPrice(e.unitPrice)}`
      : null;
  const method = paymentMethodLabel(e.paymentMethod);
  return (
    <InfoCard>
      <Text variant="bodyMedium">{formatTurkeyDate(e.occurredAt)}</Text>
      <Text variant="titleMedium">{`${e.categoryLabel}${method ? ` (${method})` : ''}`}</Text>
      {e.description && <Text variant="bodyMedium">{e.description}</Text>}
      {qty && <Text variant="bodyMedium">{qty}</Text>}
      <Text variant="titleMedium" style={styles.amount}>
        {entryAmountText(e)}
      </Text>
      {e.actorName && <Text variant="bodyMedium">{`İşlemi yapan: ${e.actorName}`}</Text>}
      {e.reversesEntryId && (
        <Tag tone="warn">{`Düzeltme kaydı · düzeltilen kayıt: ${formatTurkeyDate(e.reversesEntryOccurredAt)}`}</Tag>
      )}
      {e.isReversed && <Tag>Ters çevrildi</Tag>}
    </InfoCard>
  );
}

const styles = StyleSheet.create({
  gap: { gap: 12 },
  buttons: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  flex: { flexGrow: 1, flexBasis: 140 },
  filter: { flexGrow: 1, flexBasis: 100 },
  note: { fontStyle: 'italic' },
  amount: { fontWeight: '700' },
});
