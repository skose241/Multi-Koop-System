import { QueryClientProvider } from '@tanstack/react-query';
import { StatusBar } from 'expo-status-bar';
import { useState } from 'react';
import { PaperProvider, Text } from 'react-native-paper';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { checkApiConfig } from './api/config';
import { AuthProvider } from './auth/AuthContext';
import { Screen } from './components/Screen';
import { RootNavigator } from './navigation/RootNavigator';
import { createQueryClient } from './queryClient';
import { theme } from './theme/theme';

export default function App() {
  const [queryClient] = useState(createQueryClient);
  const [configError] = useState(checkApiConfig);

  return (
    <SafeAreaProvider>
      <PaperProvider theme={theme}>
        <StatusBar style="dark" />
        {configError ? (
          <Screen>
            <Text variant="headlineSmall" accessibilityRole="header">
              Uygulama ayarı hatalı
            </Text>
            <Text variant="bodyLarge">{configError}</Text>
          </Screen>
        ) : (
          <QueryClientProvider client={queryClient}>
            <AuthProvider>
              <RootNavigator />
            </AuthProvider>
          </QueryClientProvider>
        )}
      </PaperProvider>
    </SafeAreaProvider>
  );
}
