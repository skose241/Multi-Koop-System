import { NavigationContainer } from '@react-navigation/native';
import { createNativeStackNavigator } from '@react-navigation/native-stack';
import { useState } from 'react';
import { ActivityIndicator, View } from 'react-native';
import { Text } from 'react-native-paper';
import { useAuth } from '../auth/AuthContext';
import { BigButton } from '../components/BigButton';
import { Screen } from '../components/Screen';
import LoginScreen from '../features/auth/LoginScreen';
import OtpPinScreen from '../features/auth/OtpPinScreen';
import AdvancePayoutScreen from '../features/advance/AdvancePayoutScreen';
import AdvanceRequestScreen from '../features/advance/AdvanceRequestScreen';
import MyAdvancesScreen from '../features/advance/MyAdvancesScreen';
import CollectCorrectScreen from '../features/collect/CollectCorrectScreen';
import CollectEntryScreen from '../features/collect/CollectEntryScreen';
import CollectQueueScreen from '../features/collect/CollectQueueScreen';
import CollectScreen from '../features/collect/CollectScreen';
import CreditSaleScreen from '../features/shop/CreditSaleScreen';
import CreditSalesTodayScreen from '../features/shop/CreditSalesTodayScreen';
import { SignOutDialog } from '../features/collect/UnsentSignOut';
import HomeScreen from '../features/home/HomeScreen';
import LedgerScreen from '../features/ledger/LedgerScreen';
import MilkRecordScreen from '../features/milk/MilkRecordScreen';
import MilkScreen from '../features/milk/MilkScreen';
import NotificationsScreen from '../features/notifications/NotificationsScreen';
import PriceHistoryScreen from '../features/prices/PriceHistoryScreen';
import PricesScreen from '../features/prices/PricesScreen';
import AnimalScreen from '../features/vet/AnimalScreen';
import AnimalsScreen from '../features/vet/AnimalsScreen';
import ChangePinScreen from '../features/settings/ChangePinScreen';
import SettingsScreen from '../features/settings/SettingsScreen';
import { navigationRef } from './navigationRef';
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
      <SignOutDialog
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

  // Ağ yokken, daha önce giriş yapmış toplayıcı için yalnızca süt toplama ekranları açılır.
  if (status === 'offline') {
    return (
      <NavigationContainer key="offline">
        <AppStack.Navigator initialRouteName="Collect" screenOptions={headerOptions}>
          <AppStack.Screen
            name="Collect"
            component={CollectScreen}
            options={{ title: 'Süt toplama' }}
          />
          <AppStack.Screen
            name="CollectEntry"
            component={CollectEntryScreen}
            options={{ title: 'Süt kaydı' }}
          />
          <AppStack.Screen
            name="CollectQueue"
            component={CollectQueueScreen}
            options={{ title: 'Gönderilecekler' }}
          />
        </AppStack.Navigator>
      </NavigationContainer>
    );
  }

  // Giriş durumuna göre ayrı yığınlar: çıkışta geri tuşuyla korumalı ekrana dönülemez.
  return (
    <NavigationContainer key="app" ref={navigationRef}>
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
          <AppStack.Screen name="Milk" component={MilkScreen} options={{ title: 'Süt' }} />
          <AppStack.Screen
            name="MilkRecord"
            component={MilkRecordScreen}
            options={{ title: 'Süt kaydı' }}
          />
          <AppStack.Screen
            name="Ledger"
            component={LedgerScreen}
            options={{ title: 'Cari hesap' }}
          />
          <AppStack.Screen
            name="Animals"
            component={AnimalsScreen}
            options={{ title: 'Hayvanlarım' }}
          />
          <AppStack.Screen name="Animal" component={AnimalScreen} options={{ title: 'Hayvan' }} />
          <AppStack.Screen name="Prices" component={PricesScreen} options={{ title: 'Fiyatlar' }} />
          <AppStack.Screen
            name="PriceHistory"
            component={PriceHistoryScreen}
            options={({ route }) => ({ title: route.params.name })}
          />
          <AppStack.Screen
            name="Notifications"
            component={NotificationsScreen}
            options={{ title: 'Bildirimler' }}
          />
          <AppStack.Screen
            name="Collect"
            component={CollectScreen}
            options={{ title: 'Süt toplama' }}
          />
          <AppStack.Screen
            name="CollectEntry"
            component={CollectEntryScreen}
            options={{ title: 'Süt kaydı' }}
          />
          <AppStack.Screen
            name="CollectQueue"
            component={CollectQueueScreen}
            options={{ title: 'Gönderilecekler' }}
          />
          <AppStack.Screen
            name="CollectCorrect"
            component={CollectCorrectScreen}
            options={{ title: 'Kaydı düzelt' }}
          />
          <AppStack.Screen
            name="MyAdvances"
            component={MyAdvancesScreen}
            options={{ title: 'Avans taleplerim' }}
          />
          <AppStack.Screen
            name="AdvanceRequest"
            component={AdvanceRequestScreen}
            options={{ title: 'Avans iste' }}
          />
          <AppStack.Screen
            name="CreditSale"
            component={CreditSaleScreen}
            options={{ title: 'Veresiye satış' }}
          />
          <AppStack.Screen
            name="CreditSalesToday"
            component={CreditSalesTodayScreen}
            options={{ title: 'Bugünkü satışlarım' }}
          />
          <AppStack.Screen
            name="AdvancePayout"
            component={AdvancePayoutScreen}
            options={{ title: 'Avans ödemesi' }}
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
