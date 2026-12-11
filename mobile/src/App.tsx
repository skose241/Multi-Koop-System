import { QueryClientProvider, type QueryClient } from '@tanstack/react-query';
import { StatusBar } from 'expo-status-bar';
import { useEffect, useState } from 'react';
import { PaperProvider, Text } from 'react-native-paper';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { checkApiConfig } from './api/config';
import { AuthProvider } from './auth/AuthContext';
import { Screen } from './components/Screen';
import { OfflineProvider } from './offline/OfflineContext';
import { RootNavigator } from './navigation/RootNavigator';
import { setupQueryLifecycle } from './lib/queryLifecycle';
import { PushManager } from './push/PushManager';
import { createQueryClient } from './queryClient';
import { theme } from './theme/theme';

/** Uygulama gövdesi; testler kendi (zamanlayıcıları kısaltılmış) QueryClient'ını verebilir. */
export function AppContent({ queryClient: injected }: { queryClient?: QueryClient }) {
  const [queryClient] = useState(() => injected ?? createQueryClient());
  const [configError] = useState(checkApiConfig);
  useEffect(() => setupQueryLifecycle(), []);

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
              <OfflineProvider>
                <RootNavigator />
                <PushManager />
              </OfflineProvider>
            </AuthProvider>
          </QueryClientProvider>
        )}
      </PaperProvider>
    </SafeAreaProvider>
  );
}

export default function App() {
  return <AppContent />;
}
