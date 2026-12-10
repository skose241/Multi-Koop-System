import { View, useWindowDimensions } from 'react-native';
import { LineChart } from 'react-native-gifted-charts';
import { ChartLabel } from '../../components/ChartLabel';
import { formatDecimal } from '../../lib/format';
import { toLineData, type StepPoint } from './priceData';

/** Basamaklı fiyat grafiği. Ekran okuyucuya kapalıdır; aynı bilgi altındaki fiyat listesidir. */
export function PriceChart({ points }: { points: StepPoint[] }) {
  const { width } = useWindowDimensions();
  const yLabels = 52;
  const plotWidth = Math.max(160, width - 40 - 32 - yLabels - 24);
  const data = toLineData(points, plotWidth).map((d) => ({
    ...d,
    labelComponent: d.label ? () => <ChartLabel text={d.label ?? ''} width={44} /> : undefined,
  }));
  const prices = points.map((p) => p.price);
  const min = Math.min(...prices);
  const max = Math.max(...prices);
  // Eksen sıfırdan başlarsa küçük fiyat değişimleri görünmez: tabanı fiyatların biraz altına çek.
  const pad = max > min ? (max - min) * 0.5 : Math.max(max * 0.1, 1);
  const offset = Math.max(0, Math.floor((min - pad) * 100) / 100);
  return (
    <View importantForAccessibility="no-hide-descendants" accessibilityElementsHidden>
      <LineChart
        data={data}
        height={180}
        width={plotWidth}
        initialSpacing={8}
        endSpacing={12}
        yAxisOffset={offset}
        maxValue={Math.ceil((max + pad - offset) * 100) / 100}
        noOfSections={4}
        yAxisLabelWidth={yLabels}
        formatYLabel={(l: string) => formatDecimal(l, 2, 2)}
        yAxisTextStyle={{ fontSize: 11 }}
        xAxisLabelTextStyle={{ fontSize: 11 }}
        color="#1B5E20"
        thickness={3}
        dataPointsColor="#1B5E20"
        isAnimated={false}
        // Kütüphane etiketleri bu süre sonra (temizlemeden) animasyonlar; 0 yapınca ekran kapandıktan sonra tetiklenmez.
        animationDuration={0}
        disableScroll
        adjustToWidth={false}
      />
    </View>
  );
}
