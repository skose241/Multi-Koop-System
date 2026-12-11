import { Text } from 'react-native-paper';
import { InfoCard } from '../../components/InfoCard';
import { Tag } from '../../components/Tag';
import { useOffline } from '../../offline/OfflineContext';
import { defaultSession } from '../../offline/clock';
import { homeSummary } from '../../offline/collectModel';
import { sessionLabel } from './labels';

/** Ana sayfa: "Süt toplama" kartı (süt kaydı girme izni olana, hanesi olmasa bile). */
export function CollectHomeCard({ onPress }: { onPress: () => void }) {
  const o = useOffline();
  const session = defaultSession(o.now());
  const s = homeSummary(o.pkg, o.queue, o.today, session);

  const label = o.storeError
    ? 'Süt toplama. Telefondaki veritabanı açılamadı.'
    : !o.pkg
      ? 'Süt toplama. İlk kullanımda internet gerekir.'
      : `Süt toplama. Bugün ${sessionLabel(session)}: ${s.total} haneden ${s.entered} girildi. ${s.pending} kayıt gönderilmeyi bekliyor.${s.problems > 0 ? ` ${s.problems} sorunlu kayıt var.` : ''}`;

  return (
    <InfoCard title="Süt toplama" onPress={onPress} accessibilityLabel={label}>
      {o.storeError ? (
        <Text variant="bodyLarge">Telefondaki kayıt veritabanı açılamadı.</Text>
      ) : !o.pkg ? (
        <Text variant="bodyLarge">
          {o.loaded
            ? 'İlk kullanımda internet gerekir. Dokunup hane listesini indirin.'
            : 'Yükleniyor...'}
        </Text>
      ) : (
        <>
          <Text variant="titleMedium">{`Bugün ${sessionLabel(session)}: ${s.entered} / ${s.total} hane girildi`}</Text>
          <Text variant="bodyLarge">{`Gönderilmeyi bekleyen: ${s.pending}`}</Text>
          {s.problems > 0 && <Tag tone="bad">{`Sorunlu kayıt: ${s.problems}`}</Tag>}
        </>
      )}
    </InfoCard>
  );
}
