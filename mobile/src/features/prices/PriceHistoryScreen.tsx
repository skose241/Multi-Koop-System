import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { Text } from 'react-native-paper';
import { useGetPriceHistory } from '../../api/generated/endpoints/fiyatlar/fiyatlar';
import { InfoCard } from '../../components/InfoCard';
import { QueryBoundary } from '../../components/QueryBoundary';
import { Heading, Row } from '../../components/Section';
import { Screen } from '../../components/Screen';
import { formatUnitPrice } from '../../lib/format';
import { ledgerUnitLabel } from '../../lib/labels';
import { formatTurkeyDate, turkeyDayOf } from '../../lib/turkeyTime';
import { useTurkeyToday } from '../../lib/useTurkeyToday';
import type { AppStackParamList } from '../../navigation/types';
import { PriceChart } from './PriceChart';
import { activeVersions, stepPoints } from './priceData';

type Props = NativeStackScreenProps<AppStackParamList, 'PriceHistory'>;

export default function PriceHistoryScreen({ route }: Props) {
  const query = useGetPriceHistory(route.params.id);
  const today = useTurkeyToday();
  return (
    <Screen onRefresh={() => query.refetch()}>
      <QueryBoundary query={{ ...query, data: query.data?.data }}>
        {({ item, versions }) => {
          const points = stepPoints(versions);
          const list = activeVersions(versions).sort((a, b) =>
            b.validFrom.localeCompare(a.validFrom),
          );
          const unit = ledgerUnitLabel(item.unit);
          return (
            <>
              <Heading>{item.name}</Heading>
              {points.length > 0 ? (
                <InfoCard title={`Fiyat grafiği (₺ / ${unit})`}>
                  <PriceChart points={points} />
                </InfoCard>
              ) : (
                <Text variant="bodyLarge">Henüz fiyat girilmemiş.</Text>
              )}
              {list.length > 0 && <Heading>Fiyat listesi</Heading>}
              {list.map((v) => {
                const day = turkeyDayOf(v.validFrom);
                const future = day !== null && day > today;
                return (
                  <InfoCard key={v.id}>
                    <Row
                      label={`${formatTurkeyDate(v.validFrom)} tarihinden${future ? ' itibaren (gelecek)' : ' beri'}`}
                      strong
                    >
                      {`${formatUnitPrice(v.price)} / ${unit}`}
                    </Row>
                  </InfoCard>
                );
              })}
            </>
          );
        }}
      </QueryBoundary>
    </Screen>
  );
}
