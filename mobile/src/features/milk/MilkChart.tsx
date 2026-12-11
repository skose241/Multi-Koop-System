import { View, useWindowDimensions } from 'react-native';
import { BarChart } from 'react-native-gifted-charts';
import { Text } from 'react-native-paper';
import { ChartLabel } from '../../components/ChartLabel';
import { formatQuantity } from '../../lib/format';
import type { RecentDay } from './milkData';

/**
 * Son günlerin süt grafiği. Kayıt olmayan günde çubuk çizilmez ve değer yazılmaz. Grafik ekran okuyucuya
 * kapalıdır; aynı bilgi altındaki liste olarak okunabilir.
 */
export function MilkChart({ days }: { days: RecentDay[] }) {
  const { width } = useWindowDimensions();
  const yLabels = 44;
  const available = Math.max(160, width - 40 /* ekran */ - 32 /* kart */ - yLabels);
  const slot = available / days.length;
  const barWidth = Math.max(10, Math.floor(slot * 0.6));
  // Dar yuvada GG.AA sığmaz: yalnızca gün numarası yazılır (tam tarih altındaki listede).
  const narrow = slot < 46;
  return (
    <View importantForAccessibility="no-hide-descendants" accessibilityElementsHidden>
      <BarChart
        data={days.map((d) => ({
          value: d.kg ?? 0,
          labelComponent: () => (
            <ChartLabel text={narrow ? d.date.slice(8) : d.label} width={Math.floor(slot)} />
          ),
          frontColor: '#2E7D32',
          topLabelComponent:
            d.kg === null
              ? undefined
              : () => (
                  <Text maxFontSizeMultiplier={1} style={{ fontSize: 11 }}>
                    {formatQuantity(d.kg)}
                  </Text>
                ),
        }))}
        barWidth={barWidth}
        spacing={Math.max(4, Math.floor(slot - barWidth))}
        initialSpacing={4}
        height={160}
        noOfSections={4}
        yAxisLabelWidth={yLabels}
        formatYLabel={(l: string) => formatQuantity(l)}
        yAxisTextStyle={{ fontSize: 11 }}
        xAxisLabelTextStyle={{ fontSize: 11 }}
        isAnimated={false}
        // Kütüphane etiketleri bu süre sonra (temizlemeden) animasyonlar; 0 yapınca ekran kapandıktan sonra tetiklenmez.
        animationDuration={0}
        disableScroll
        hideRules={false}
      />
    </View>
  );
}
