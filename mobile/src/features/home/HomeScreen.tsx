import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useQueryClient } from '@tanstack/react-query';
import { Text } from 'react-native-paper';
import { useListAdvanceRequests } from '../../api/generated/endpoints/avans/avans';
import { useGetHouseholdBalance } from '../../api/generated/endpoints/cari-hesap/cari-hesap';
import { useListMyNotifications } from '../../api/generated/endpoints/bildirimler/bildirimler';
import { useListPriceItems } from '../../api/generated/endpoints/fiyatlar/fiyatlar';
import { useGetHouseholdMilkReport } from '../../api/generated/endpoints/süt-takip/süt-takip';
import {
  useListMyAnimals,
  useListMyUpcomingChecks,
} from '../../api/generated/endpoints/veteriner/veteriner';
import { useAuth } from '../../auth/AuthContext';
import { BalanceText, balanceLabel } from '../../components/BalanceText';
import { BigButton } from '../../components/BigButton';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { Row } from '../../components/Section';
import { Screen } from '../../components/Screen';
import { Tag } from '../../components/Tag';
import { formatKg, formatMoney, formatUnitPrice } from '../../lib/format';
import type { BalanceOverviewDto } from '../../api/generated/model';
import { balanceKind, checkKindLabel, ledgerUnitLabel } from '../../lib/labels';
import { formatTurkeyDate } from '../../lib/turkeyTime';
import { useTurkeyToday } from '../../lib/useTurkeyToday';
import type { AppStackParamList } from '../../navigation/types';
import { periodText } from '../ledger/LedgerScreen';
import { hasMilkRecord } from '../milk/milkData';
import { openAdvanceParams } from '../advance/advanceQueries';
import { advanceStatusText, advanceStatusTone } from '../advance/advanceLabels';
import { CollectHomeCard } from '../collect/CollectHomeCard';
import { QueryCard } from './QueryCard';

type Props = NativeStackScreenProps<AppStackParamList, 'Home'>;
type Nav = Props['navigation'];

export default function HomeScreen({ navigation }: Props) {
  const { me, hasPermission } = useAuth();
  const client = useQueryClient();
  const householdId = me?.householdId ?? null;

  return (
    <Screen onRefresh={() => client.refetchQueries({ type: 'active' })}>
      <Text variant="headlineSmall" accessibilityRole="header">
        {me ? `Merhaba, ${me.fullName}` : 'Merhaba'}
      </Text>
      {hasPermission('Milk.Record.Create') && (
        <CollectHomeCard onPress={() => navigation.navigate('Collect')} />
      )}
      {(hasPermission('Credit.Sale.Create') || hasPermission('Credit.Sale.CreateAnyDate')) && (
        <InfoCard
          title="Veresiye satış"
          onPress={() => navigation.navigate('CreditSale')}
          accessibilityLabel="Veresiye satış. Fiş toplamını hanenin hesabına yazın. Açmak için dokunun"
        >
          <Text variant="bodyLarge">Fiş toplamını hanenin hesabına yazın.</Text>
        </InfoCard>
      )}
      {hasPermission('Advance.Payout') && (
        <InfoCard
          title="Avans ödemesi"
          onPress={() => navigation.navigate('AdvancePayout')}
          accessibilityLabel="Avans ödemesi. Onaylı avansları görün ve nakit ödemeyi kaydedin. Açmak için dokunun"
        >
          <Text variant="bodyLarge">Onaylı avansları görün, nakit ödemeyi kaydedin.</Text>
        </InfoCard>
      )}
      {householdId === null ? (
        <Notice kind="info">
          Hesabınıza bağlı bir hane yok; bu yüzden süt, cari hesap ve hayvan bilgileri gösterilmez.
        </Notice>
      ) : (
        <>
          {hasPermission('Ledger.View.Own') && (
            <BalanceCard householdId={householdId} navigation={navigation} />
          )}
          {hasPermission('Advance.Request.Own') && (
            <AdvanceCard householdId={householdId} navigation={navigation} />
          )}
          {hasPermission('Milk.Record.View.Own') && (
            <MilkTodayCard householdId={householdId} navigation={navigation} />
          )}
          {hasPermission('Vet.Records.View.Own') && <VetCheckCard navigation={navigation} />}
          {hasPermission('Vet.Animals.View.Own') && <AnimalsCard navigation={navigation} />}
        </>
      )}
      <PricesCard navigation={navigation} />
      <NotificationsCard navigation={navigation} />
      <BigButton mode="outlined" onPress={() => navigation.navigate('Settings')}>
        Ayarlar
      </BigButton>
    </Screen>
  );
}

/** Kartın göstereceği bakiye: şimdiki dönem varsa o; yoksa en son dönem; hiç dönem yoksa null. */
export function balanceCardModel(d: BalanceOverviewDto) {
  const main = d.currentPeriod
    ? { kind: 'current' as const, period: d.currentPeriod, balance: d.current.closingBalance }
    : d.previous[0]
      ? {
          kind: 'last' as const,
          period: d.previous[0].period,
          balance: d.previous[0].summary.closingBalance,
        }
      : null;
  // Henüz kapanmamış önceki dönem: devir kaydı yok, bu tutar güncel bakiyeye DAHİL DEĞİLDİR (toplanmaz).
  const open = d.currentPeriod ? d.previous.find((p) => p.period.status === 'Open') : undefined;
  const openBalance = open && balanceKind(open.summary.closingBalance) !== 'zero' ? open : null;
  return { main, openBalance };
}

function BalanceCard({ householdId, navigation }: { householdId: string; navigation: Nav }) {
  const query = useGetHouseholdBalance(householdId);
  return (
    <QueryCard
      title="Bu dönemki bakiye"
      titleFor={(d) =>
        balanceCardModel(d).main?.kind === 'last' ? 'Son dönem bakiyesi' : 'Bu dönemki bakiye'
      }
      query={{ ...query, data: query.data?.data }}
      onPress={() => navigation.navigate('Ledger')}
      accessibilityLabel={(d) => {
        const { main, openBalance } = balanceCardModel(d);
        if (!main) return 'Henüz dönem yok';
        return [
          periodText(main.period),
          balanceLabel(main.balance),
          openBalance &&
            `Önceki dönem ${periodText(openBalance.period)} henüz kapanmadı: ${balanceLabel(openBalance.summary.closingBalance)}. Bu tutar bakiyeye dahil değildir`,
        ]
          .filter(Boolean)
          .join('. ');
      }}
    >
      {(d) => {
        const { main, openBalance } = balanceCardModel(d);
        if (!main) return <Text variant="bodyLarge">Henüz dönem yok.</Text>;
        return (
          <>
            <Text variant="bodyMedium">{periodText(main.period)}</Text>
            <BalanceText value={main.balance} />
            {openBalance && (
              <Text variant="bodyMedium">
                {`Önceki dönem (${periodText(openBalance.period)}) henüz kapanmadı: ${balanceLabel(openBalance.summary.closingBalance)}. Bu tutar yukarıdaki bakiyeye dahil değildir.`}
              </Text>
            )}
          </>
        );
      }}
    </QueryCard>
  );
}

/** Avans kartı: açık talep varsa durumu ve tutarı, yoksa "Avans iste". Yalnızca kendi hanenin talebi sorulur. */
function AdvanceCard({ householdId, navigation }: { householdId: string; navigation: Nav }) {
  const query = useListAdvanceRequests(openAdvanceParams(householdId));
  const open = query.data?.data.items[0];
  return (
    <QueryCard
      title="Avans"
      query={{ ...query, data: query.data?.data }}
      onPress={() => navigation.navigate(open ? 'MyAdvances' : 'AdvanceRequest')}
      accessibilityLabel={(d) => {
        const a = d.items[0];
        return a
          ? `${advanceStatusText(a)}. ${formatMoney(a.amount)}`
          : 'Açık talebiniz yok. Avans istemek için dokunun';
      }}
    >
      {(d) => {
        const a = d.items[0];
        return a ? (
          <>
            <Tag tone={advanceStatusTone(a)}>{advanceStatusText(a)}</Tag>
            <Text variant="titleMedium">{formatMoney(a.amount)}</Text>
          </>
        ) : (
          <Text variant="bodyLarge">Açık talebiniz yok. Avans iste.</Text>
        );
      }}
    </QueryCard>
  );
}

function MilkTodayCard({ householdId, navigation }: { householdId: string; navigation: Nav }) {
  const today = useTurkeyToday();
  const query = useGetHouseholdMilkReport(householdId, { from: today, to: today });
  return (
    <QueryCard
      title="Bugünkü süt"
      query={{ ...query, data: query.data?.data }}
      onPress={() => navigation.navigate('Milk')}
      accessibilityLabel={(report) => {
        const day = report.days.find((d) => d.date === today);
        if (!day || !hasMilkRecord(day)) return 'Kayıt yok';
        const kg = (v: typeof day.morningKg) => (v !== null ? formatKg(v) : 'kayıt yok');
        return `Sabah ${kg(day.morningKg)}, akşam ${kg(day.eveningKg)}`;
      }}
    >
      {(report) => {
        const day = report.days.find((d) => d.date === today);
        const has = day !== undefined && hasMilkRecord(day);
        return has ? (
          <>
            <Row label="Sabah">
              {day.morningKg !== null ? formatKg(day.morningKg) : 'Kayıt yok'}
            </Row>
            <Row label="Akşam">
              {day.eveningKg !== null ? formatKg(day.eveningKg) : 'Kayıt yok'}
            </Row>
          </>
        ) : (
          <Text variant="bodyLarge">Bugün için süt kaydı yok.</Text>
        );
      }}
    </QueryCard>
  );
}

function VetCheckCard({ navigation }: { navigation: Nav }) {
  const query = useListMyUpcomingChecks({ days: 60 });
  return (
    <QueryCard
      title="Yaklaşan veteriner kontrolü"
      query={{ ...query, data: query.data?.data }}
      hide={(checks) => checks.length === 0}
      onPress={() => navigation.navigate('Animals', { tab: 'checks' })}
      accessibilityLabel={(checks) => {
        const c = [...checks].sort((a, b) => a.checkDate.localeCompare(b.checkDate))[0];
        if (!c) return '';
        const tags =
          c.animals.length > 0 ? `, küpe no ${c.animals.map((a) => a.earTag).join(', ')}` : '';
        const more = checks.length > 1 ? `. Toplam ${checks.length} yaklaşan kontrol` : '';
        return `${formatTurkeyDate(c.checkDate)} ${checkKindLabel(c.checkKind)}${tags}${more}`;
      }}
    >
      {(checks) => {
        const c = [...checks].sort((a, b) => a.checkDate.localeCompare(b.checkDate))[0]!;
        return (
          <>
            <Text variant="titleMedium">{`${formatTurkeyDate(c.checkDate)} · ${checkKindLabel(c.checkKind)}`}</Text>
            {c.animals.length > 0 && (
              <Text variant="bodyMedium">{`Küpe no: ${c.animals.map((a) => a.earTag).join(', ')}`}</Text>
            )}
            {checks.length > 1 && (
              <Text variant="bodyMedium">{`Toplam ${checks.length} yaklaşan kontrol`}</Text>
            )}
          </>
        );
      }}
    </QueryCard>
  );
}

function AnimalsCard({ navigation }: { navigation: Nav }) {
  const query = useListMyAnimals({ page: 1, pageSize: 1, status: 'Active' });
  return (
    <QueryCard
      title="Hayvanlarım"
      query={{ ...query, data: query.data?.data }}
      onPress={() => navigation.navigate('Animals', { tab: 'animals' })}
      accessibilityLabel={(d) =>
        Number(d.totalCount) > 0
          ? `${Number(d.totalCount)} aktif hayvanınız var`
          : 'Kayıtlı aktif hayvanınız yok'
      }
    >
      {(d) => (
        <Text variant="bodyLarge">
          {Number(d.totalCount) > 0
            ? `${Number(d.totalCount)} aktif hayvanınız var`
            : 'Kayıtlı aktif hayvanınız yok'}
        </Text>
      )}
    </QueryCard>
  );
}

function PricesCard({ navigation }: { navigation: Nav }) {
  const query = useListPriceItems();
  return (
    <QueryCard
      title="Fiyatlar"
      query={{ ...query, data: query.data?.data }}
      onPress={() => navigation.navigate('Prices')}
      accessibilityLabel={(items) => {
        const milk = items.find((i) => i.module === 'Milk' && i.unit === 'Kg');
        return milk && milk.currentPrice !== null
          ? `${milk.name}: ${formatUnitPrice(milk.currentPrice)} / ${ledgerUnitLabel(milk.unit)}`
          : 'Güncel fiyatlar';
      }}
    >
      {(items) => {
        const milk = items.find((i) => i.module === 'Milk' && i.unit === 'Kg');
        return milk && milk.currentPrice !== null ? (
          <Text variant="titleMedium">
            {`${milk.name}: ${formatUnitPrice(milk.currentPrice)} / ${ledgerUnitLabel(milk.unit)}`}
          </Text>
        ) : (
          <Text variant="bodyLarge">Güncel fiyatları görmek için dokunun.</Text>
        );
      }}
    </QueryCard>
  );
}

function NotificationsCard({ navigation }: { navigation: Nav }) {
  const query = useListMyNotifications({ page: 1, pageSize: 1 });
  return (
    <QueryCard
      title="Bildirimler"
      query={{ ...query, data: query.data?.data }}
      onPress={() => navigation.navigate('Notifications')}
      accessibilityLabel={(d) =>
        Number(d.unreadCount) > 0
          ? `${Number(d.unreadCount)} okunmamış bildirim`
          : 'Okunmamış bildirim yok'
      }
    >
      {(d) => (
        <Text variant="titleMedium">
          {Number(d.unreadCount) > 0
            ? `${Number(d.unreadCount)} okunmamış bildirim`
            : 'Okunmamış bildirim yok'}
        </Text>
      )}
    </QueryCard>
  );
}
