import { NavigationContainer } from '@react-navigation/native';
import { createNativeStackNavigator } from '@react-navigation/native-stack';
import { useState } from 'react';
import { ActivityIndicator, View } from 'react-native';
import { Text } from 'react-native-paper';
import { useAuth } from '../auth/AuthContext';
import { BigButton } from '../components/BigButton';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { Screen } from '../components/Screen';
import LoginScreen from '../features/auth/LoginScreen';
import OtpPinScreen from '../features/auth/OtpPinScreen';
import HomeScreen from '../features/home/HomeScreen';
import ChangePinScreen from '../features/settings/ChangePinScreen';
import SettingsScreen from '../features/settings/SettingsScreen';
import type { AppStackParamList, AuthStackParamList } from './types';

const AuthStack = createNativeStackNavigator<AuthStackParamList>();
const AppStack = createNativeStackNavigator<AppStackParamList>();

const headerOptions = {
  headerTitleStyle: { fontSize: 20 },
  headerBackButtonDisplayMode: 'minimal' as const,
};

const UNAVAILABLE_TEXT = {
  network:
    'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edip tekrar deneyin. Oturumunuz korunuyor.',
  server: 'Sunucuda geçici bir sorun var. Biraz sonra tekrar deneyin. Oturumunuz korunuyor.',
  storage:
    'Telefonun güvenli deposu okunamadı. Tekrar deneyin; olmazsa telefonu yeniden başlatın. Oturumunuz silinmedi.',
} as const;

function Unavailable() {
  const { retryBootstrap, signOut, unavailableReason } = useAuth();
  const [confirm, setConfirm] = useState(false);
  return (
    <Screen>
      <Text variant="headlineSmall" accessibilityRole="header">
        {unavailableReason === 'network' ? 'Bağlantı yok' : 'Giriş yapılamadı'}
      </Text>
      <Text variant="bodyLarge">{UNAVAILABLE_TEXT[unavailableReason]}</Text>
      <BigButton onPress={retryBootstrap}>Tekrar dene</BigButton>
      <BigButton mode="outlined" onPress={() => setConfirm(true)}>
        Bu telefondan çık
      </BigButton>
      <ConfirmDialog
        visible={confirm}
        title="Bu telefondan çıkılsın mı?"
        message="Bu telefondaki oturum silinir ve tekrar girişte PIN'iniz gerekir. Sunucudaki oturum bir süre açık kalabilir."
        confirmLabel="Evet, çık"
        onCancel={() => setConfirm(false)}
        onConfirm={() => {
          setConfirm(false);
          void signOut({ force: true });
        }}
      />
    </Screen>
  );
}

export function RootNavigator() {
  const { status } = useAuth();

  if (status === 'loading') {
    return (
      <View style={{ flex: 1, alignItems: 'center', justifyContent: 'center' }}>
        <ActivityIndicator size="large" accessibilityLabel="Yükleniyor" />
      </View>
    );
  }
  if (status === 'unavailable') return <Unavailable />;

  // Giriş durumuna göre ayrı yığınlar: çıkışta geri tuşuyla korumalı ekrana dönülemez.
  return (
    <NavigationContainer>
      {status === 'authenticated' ? (
        <AppStack.Navigator screenOptions={headerOptions}>
          <AppStack.Screen name="Home" component={HomeScreen} options={{ title: 'Multi-Koop' }} />
          <AppStack.Screen
            name="Settings"
            component={SettingsScreen}
            options={{ title: 'Ayarlar' }}
          />
          <AppStack.Screen
            name="ChangePin"
            component={ChangePinScreen}
            options={{ title: 'PIN değiştir' }}
          />
        </AppStack.Navigator>
      ) : (
        <AuthStack.Navigator screenOptions={headerOptions}>
          <AuthStack.Screen
            name="Login"
            component={LoginScreen}
            options={{ title: 'Multi-Koop' }}
          />
          <AuthStack.Screen
            name="OtpPin"
            component={OtpPinScreen}
            options={{ title: 'İlk giriş / PIN' }}
          />
        </AuthStack.Navigator>
      )}
    </NavigationContainer>
  );
}
