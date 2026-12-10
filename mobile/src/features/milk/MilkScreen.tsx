import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { StyleSheet, View } from 'react-native';
import { ActivityIndicator, Text } from 'react-native-paper';
import { useGetHouseholdMilkReport } from '../../api/generated/endpoints/süt-takip/süt-takip';
import type { MilkDayDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { QueryBoundary } from '../../components/QueryBoundary';
import { Row } from '../../components/Section';
import { Screen } from '../../components/Screen';
import { Tag } from '../../components/Tag';
import { formatKg, formatMoney } from '../../lib/format';
import {
  addDays,
  addMonths,
  formatTurkeyDate,
  monthBounds,
  monthLabel,
} from '../../lib/turkeyTime';
import type { AppStackParamList } from '../../navigation/types';
import { useTurkeyToday } from '../../lib/useTurkeyToday';
import { MilkChart } from './MilkChart';
import { hasMilkRecord, recentDays } from './milkData';

type Props = NativeStackScreenProps<AppStackParamList, 'Milk'>;

const CHART_DAYS = 7;

export default function MilkScreen({ navigation }: Props) {
  const { me } = useAuth();
  const client = useQueryClient();
  const householdId = me?.householdId ?? '';
  const today = useTurkeyToday();
  const currentMonth = today.slice(0, 7);
  // Kullanıcı ay seçmediyse içinde bulunulan ay izlenir (gece yarısı ay değişirse kendiliğinden güncellenir).
  const [picked, setMonth] = useState<string | null>(null);
  const month = picked ?? currentMonth;
  const { first, last } = monthBounds(month);
  const to = last > today ? today : last;
  const query = useGetHouseholdMilkReport(
    householdId,
    { from: first, to },
    { query: { enabled: householdId !== '' } },
  );

  if (!me?.householdId) {
    return (
      <Screen>
        <Notice kind="info">Hesabınıza bağlı bir hane yok.</Notice>
      </Screen>
    );
  }

  return (
    <Screen onRefresh={() => client.refetchQueries({ type: 'active' })}>
      <View style={styles.nav}>
        <Text variant="titleLarge" accessibilityRole="header" style={styles.month}>
          {monthLabel(month)}
        </Text>
        <View style={styles.navButtons}>
          <BigButton
            mode="outlined"
            style={styles.flex}
            onPress={() => setMonth(addMonths(month, -1))}
          >
            Önceki ay
          </BigButton>
          <BigButton
            mode="outlined"
            style={styles.flex}
            disabled={month >= currentMonth}
            onPress={() => setMonth(addMonths(month, 1))}
          >
            Sonraki ay
          </BigButton>
        </View>
      </View>
      <QueryBoundary query={{ ...query, data: query.data?.data }}>
        {(report) => {
          const withAmounts = report.includesAmounts === true;
          const days = report.days
            .filter(hasMilkRecord)
            .sort((a, b) => b.date.localeCompare(a.date));
          return (
            <>
              <InfoCard title="Ay toplamı">
                {days.length === 0 ? (
                  <Text variant="bodyLarge">Bu ayda süt kaydı yok.</Text>
                ) : (
                  <>
                    <Text variant="headlineSmall" style={styles.strong}>
                      {formatKg(report.totalKg)}
                    </Text>
                    <Row label="Kayıt sayısı">{String(report.recordCount)}</Row>
                    {withAmounts && report.totalAmount !== null && (
                      <Row label="Süt alacağı">{formatMoney(report.totalAmount)}</Row>
                    )}
                  </>
                )}
              </InfoCard>
              {month === currentMonth && <RecentChart householdId={householdId} today={today} />}
              {days.map((d) => (
                <DayCard
                  key={d.date}
                  day={d}
                  withAmounts={withAmounts}
                  onOpen={(id) => navigation.navigate('MilkRecord', { id })}
                />
              ))}
            </>
          );
        }}
      </QueryBoundary>
    </Screen>
  );
}

/**
 * Son 7 gün: ay listesinden BAĞIMSIZ kendi isteğiyle gelir (ay başında önceki aya taşan günler "kayıt yok"
 * görünmesin). Yalnızca içinde bulunulan ayda gösterilir; hata/yükleme grafiğe özeldir, listeyi etkilemez.
 */
function RecentChart({ householdId, today }: { householdId: string; today: string }) {
  const from = addDays(today, -(CHART_DAYS - 1));
  const query = useGetHouseholdMilkReport(householdId, { from, to: today });
  if (query.data === undefined) {
    if (query.isError) return null; // grafik isteğe bağlı; liste asıl bilgidir
    return (
      <InfoCard title={`Son ${CHART_DAYS} gün (kg)`}>
        <ActivityIndicator accessibilityLabel="Grafik yükleniyor" />
      </InfoCard>
    );
  }
  const recent = recentDays(query.data.data.days, today, CHART_DAYS);
  if (!recent.some((d) => d.kg !== null)) return null;
  return (
    <InfoCard title={`Son ${CHART_DAYS} gün (kg)`}>
      <MilkChart days={recent} />
    </InfoCard>
  );
}

function SessionRow({
  name,
  date,
  kg,
  recordId,
  corrected,
  onOpen,
}: {
  name: string;
  date?: string;
  kg: number | string | null;
  recordId: string | null;
  corrected: boolean;
  onOpen: (id: string) => void;
}) {
  if (kg === null || recordId === null) {
    return <Row label={name}>Kayıt yok</Row>;
  }
  return (
    <BigButton
      mode="text"
      compact
      contentStyle={styles.sessionContent}
      onPress={() => onOpen(recordId)}
      accessibilityLabel={`${date ? `${date}, ` : ''}${name} ${formatKg(kg)}${corrected ? ', düzeltilmiş kayıt' : ''}. Ayrıntı için dokunun`}
    >
      {`${name}: ${formatKg(kg)}${corrected ? ' (düzeltildi)' : ''}`}
    </BigButton>
  );
}

function DayCard({
  day,
  withAmounts,
  onOpen,
}: {
  day: MilkDayDto;
  withAmounts: boolean;
  onOpen: (id: string) => void;
}) {
  const corrected = day.morningCorrected || day.eveningCorrected;
  return (
    <InfoCard title={formatTurkeyDate(day.date)}>
      <SessionRow
        name="Sabah"
        date={formatTurkeyDate(day.date)}
        kg={day.morningKg}
        recordId={day.morningRecordId}
        corrected={day.morningCorrected}
        onOpen={onOpen}
      />
      <SessionRow
        name="Akşam"
        date={formatTurkeyDate(day.date)}
        kg={day.eveningKg}
        recordId={day.eveningRecordId}
        corrected={day.eveningCorrected}
        onOpen={onOpen}
      />
      <Row label="Gün toplamı" strong>
        {formatKg(day.totalKg)}
      </Row>
      {withAmounts && day.amount !== null && <Row label="Tutar">{formatMoney(day.amount)}</Row>}
      {corrected && <Tag tone="warn">Düzeltilmiş kayıt var</Tag>}
    </InfoCard>
  );
}

const styles = StyleSheet.create({
  nav: { gap: 8 },
  month: { textAlign: 'center' },
  navButtons: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  flex: { flexGrow: 1, flexBasis: 140 },
  strong: { fontWeight: '700' },
  sessionContent: { justifyContent: 'flex-start', minHeight: 56 },
});
