import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, AppState, View } from 'react-native';
import { Text, TextInput } from 'react-native-paper';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { Screen } from '../../components/Screen';
import { Tag } from '../../components/Tag';
import { formatKg } from '../../lib/format';
import type { AppStackParamList } from '../../navigation/types';
import { allowedDays, defaultSession } from '../../offline/clock';
import { buildCollectView, type CollectRow } from '../../offline/collectModel';
import { gramsToKg } from '../../offline/kg';
import { useOffline } from '../../offline/OfflineContext';
import type { Session } from '../../offline/types';
import { OfflineBanner } from './OfflineBanner';
import { SignOutDialog } from './UnsentSignOut';
import { STATUS_TEXT, STATUS_TONE, dayLabel, sessionLabel } from './labels';

type Props = NativeStackScreenProps<AppStackParamList, 'Collect'>;

const PAGE = 50;

export default function CollectScreen({ navigation, route }: Props) {
  const auth = useAuth();
  const o = useOffline();
  const { pkg, queue, today } = o;
  const offlineMode = auth.status === 'offline';

  const [picked, setPicked] = useState<{ date: string; follow: boolean } | null>(null);
  // Sağım: kullanıcı elle seçmediyse saate göre kendiliğinden izler (uygulama öne gelince ve her dakika yeniden bakılır).
  const [chosenSession, setSession] = useState<Session | null>(null);
  const [, setClockTick] = useState(0);
  useEffect(() => {
    const timer = setInterval(() => setClockTick((n) => n + 1), 60_000);
    const sub = AppState.addEventListener('change', (s) => {
      if (s === 'active') setClockTick((n) => n + 1);
    });
    return () => {
      clearInterval(timer);
      sub.remove();
    };
  }, []);
  const session = chosenSession ?? defaultSession(o.now());
  const [routeId, setRouteId] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [shown, setShown] = useState(PAGE);
  const [confirmExit, setConfirmExit] = useState(false);
  const [downloading, setDownloading] = useState(false);
  const [downloadFailed, setDownloadFailed] = useState(false);

  // Gün: "bugün" seçiliyse gece yarısı geçince yeni güne kayar; geri gün seçiliyse sınır dışına çıkarsa bugüne döner.
  const maxBack = pkg?.maxBackdateDays ?? 2;
  const days = allowedDays(today, maxBack);
  const date = picked && !picked.follow && days.includes(picked.date) ? picked.date : today;

  const view = useMemo(
    () => (pkg ? buildCollectView({ pkg, queue, routeId, date, session, query }) : null),
    [pkg, queue, routeId, date, session, query],
  );
  const activeRoute = pkg?.routes.find((r) => r.id === routeId) ?? pkg?.routes[0] ?? null;
  const pending = queue.filter((q) => q.status === 'pending').length;
  const problems = queue.filter((q) => q.status === 'problem').length;

  const download = async () => {
    setDownloading(true);
    setDownloadFailed(false);
    const r = await o.refreshPackage(true);
    setDownloading(false);
    setDownloadFailed(r === 'failed' || r === 'skipped');
  };

  const open = (row: CollectRow) =>
    navigation.navigate('CollectEntry', {
      householdId: row.household.id,
      date,
      session,
      routeId: activeRoute?.id ?? null,
    });

  return (
    <Screen
      onRefresh={async () => {
        await o.syncNow();
        await o.refreshPackage(true);
      }}
    >
      <OfflineBanner />
      {route.params?.saved && <Notice kind="info">{route.params.saved}</Notice>}
      {o.storeError && (
        <Notice kind="error">
          Telefondaki kayıt veritabanı açılamadı. Uygulamayı kapatıp açın; olmazsa telefonda yer
          olup olmadığına bakın. Kayıt girmeden önce muhasebeye haber verin.
        </Notice>
      )}

      {!pkg && !o.storeError && (
        <>
          {!o.loaded ? (
            <ActivityIndicator size="large" accessibilityLabel="Yükleniyor" />
          ) : (
            <>
              <Notice kind={downloadFailed ? 'error' : 'info'}>
                {offlineMode || !o.online
                  ? 'İlk kullanımda internet gerekir. İnternete bağlanınca hane listesi indirilir.'
                  : downloadFailed
                    ? 'Hane listesi indirilemedi. Biraz sonra tekrar deneyin.'
                    : 'Hane listesi henüz indirilmedi.'}
              </Notice>
              <BigButton loading={downloading} onPress={() => void download()}>
                Hane listesini indir
              </BigButton>
            </>
          )}
        </>
      )}

      {pkg && view && (
        <>
          <InfoCard
            title="Gönderim"
            onPress={() => navigation.navigate('CollectQueue')}
            accessibilityLabel={`Gönderim. ${pending} kayıt bekliyor, ${problems} sorunlu. Ayrıntı için dokunun.`}
          >
            <Text variant="bodyLarge">{`Gönderilmeyi bekleyen: ${pending}`}</Text>
            {problems > 0 && <Tag tone="bad">{`Sorunlu kayıt: ${problems}`}</Tag>}
            <Text variant="bodyMedium">Ayrıntı ve "Şimdi gönder" için dokunun.</Text>
          </InfoCard>

          <Text variant="titleMedium">Gün</Text>
          {days.map((d) => (
            <BigButton
              key={d}
              mode={d === date ? 'contained' : 'outlined'}
              onPress={() => setPicked({ date: d, follow: d === today })}
              accessibilityLabel={`${dayLabel(d, today)}${d === date ? ', seçili' : ''}`}
            >
              {dayLabel(d, today)}
            </BigButton>
          ))}

          <Text variant="titleMedium">Sağım</Text>
          <View style={{ flexDirection: 'row', gap: 12 }}>
            {(['Morning', 'Evening'] as const).map((s) => (
              <BigButton
                key={s}
                style={{ flex: 1 }}
                mode={s === session ? 'contained' : 'outlined'}
                onPress={() => setSession(s)}
                accessibilityLabel={`${sessionLabel(s)}${s === session ? ', seçili' : ''}`}
              >
                {sessionLabel(s)}
              </BigButton>
            ))}
          </View>

          {pkg.routes.length > 1 && (
            <>
              <Text variant="titleMedium">Güzergah</Text>
              {pkg.routes.map((r) => (
                <BigButton
                  key={r.id}
                  mode={r.id === activeRoute?.id ? 'contained' : 'outlined'}
                  onPress={() => setRouteId(r.id)}
                  accessibilityLabel={`${r.name}${r.id === activeRoute?.id ? ', seçili' : ''}`}
                >
                  {r.name}
                </BigButton>
              ))}
            </>
          )}

          <InfoCard title={`${sessionLabel(session)} sağımı`}>
            {view.hasRoutes ? (
              <Text variant="titleMedium">{`Kalan hane: ${view.remaining} / ${view.routeTotal}`}</Text>
            ) : (
              <Text variant="bodyLarge">Size atanmış güzergah yok. Aşağıdan hane arayın.</Text>
            )}
            <Text variant="titleMedium">{`Toplam: ${formatKg(gramsToKg(view.totalGrams))}`}</Text>
          </InfoCard>

          <TextInput
            mode="outlined"
            label="Hane ara (ad ya da üye no)"
            accessibilityLabel="Hane ara"
            value={query}
            onChangeText={(t) => {
              setQuery(t);
              setShown(PAGE);
            }}
            autoCorrect={false}
            style={{ fontSize: 20 }}
          />

          {view.rows.length === 0 && (
            <Notice kind="info">
              {query.trim() ? 'Aramaya uyan hane yok.' : 'Bu güzergahta hane yok.'}
            </Notice>
          )}
          {view.rows.slice(0, shown).map((row) => (
            <HouseholdCard key={row.household.id} row={row} onPress={() => open(row)} />
          ))}
          {view.rows.length > shown && (
            <BigButton mode="outlined" onPress={() => setShown((n) => n + PAGE)}>
              {`Daha fazla göster (${view.rows.length - shown})`}
            </BigButton>
          )}
        </>
      )}

      {offlineMode && (
        <>
          <BigButton mode="outlined" onPress={() => setConfirmExit(true)}>
            Bu telefondan çık
          </BigButton>
          <SignOutDialog
            visible={confirmExit}
            userId={o.userId}
            title="Bu telefondan çıkılsın mı?"
            message="Bu telefondaki oturum silinir ve tekrar girişte PIN'iniz gerekir. Sunucudaki oturum bir süre açık kalabilir."
            confirmLabel="Evet, çık"
            onCancel={() => setConfirmExit(false)}
            onSendFirst={() => {
              setConfirmExit(false);
              navigation.navigate('CollectQueue');
            }}
            onConfirm={() => {
              setConfirmExit(false);
              void auth.signOut({ force: true });
            }}
          />
        </>
      )}
    </Screen>
  );
}

function HouseholdCard({ row, onPress }: { row: CollectRow; onPress: () => void }) {
  const status = STATUS_TEXT[row.status];
  const kg = row.kg ? formatKg(row.kg) : null;
  return (
    <InfoCard
      onPress={onPress}
      accessibilityLabel={`Üye no ${row.household.memberNo}, ${row.household.displayName}. ${status}${kg ? `, ${kg}` : ''}${row.offRoute ? '. Güzergah dışı' : ''}`}
    >
      <Text variant="titleLarge">{row.household.memberNo}</Text>
      <Text variant="titleMedium">{row.household.displayName}</Text>
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8, alignItems: 'center' }}>
        <Tag tone={STATUS_TONE[row.status]}>{status}</Tag>
        {row.offRoute && <Tag>Güzergah dışı</Tag>}
      </View>
      {kg && <Text variant="titleMedium">{kg}</Text>}
      {row.queue?.lastErrorMessage && row.queue.status === 'pending' && (
        <Text variant="bodyMedium">{row.queue.lastErrorMessage}</Text>
      )}
    </InfoCard>
  );
}
