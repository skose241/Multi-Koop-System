import { Text } from 'react-native';

/**
 * Grafik ekseni etiketi. Büyük yazı boyutunda etiketler çakışıp taşmasın diye yazı ölçeği sınırlandırılır
 * (grafik zaten ekran okuyucuya kapalıdır, aynı bilgi altındaki listede okunur).
 */
export function ChartLabel({ text, width }: { text: string; width?: number }) {
  return (
    <Text
      maxFontSizeMultiplier={1}
      numberOfLines={1}
      style={{ fontSize: 11, color: '#424242', textAlign: 'center', width }}
    >
      {text}
    </Text>
  );
}
