import { MD3LightTheme, configureFonts } from 'react-native-paper';

/** Okunaklı, kontrastı yüksek tema: eski ekranlar ve düşük dijital okuryazarlık için büyük yazı. */
export const theme = {
  ...MD3LightTheme,
  roundness: 3,
  colors: {
    ...MD3LightTheme.colors,
    primary: '#1B5E20',
    onPrimary: '#FFFFFF',
    background: '#FFFFFF',
    surface: '#FFFFFF',
    error: '#B00020',
  },
  fonts: configureFonts({
    config: {
      bodyLarge: { fontSize: 18, lineHeight: 26 },
      bodyMedium: { fontSize: 17, lineHeight: 24 },
      labelLarge: { fontSize: 18 },
      titleLarge: { fontSize: 26, lineHeight: 34 },
      headlineSmall: { fontSize: 26, lineHeight: 34 },
    },
  }),
};

export const TOUCH_TARGET = 56;
