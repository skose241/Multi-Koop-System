import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { Text } from 'react-native-paper';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { Screen } from '../../components/Screen';
import type { AppStackParamList } from '../../navigation/types';

type Props = NativeStackScreenProps<AppStackParamList, 'Home'>;

export default function HomeScreen({ navigation }: Props) {
  const { me } = useAuth();
  return (
    <Screen>
      <Text variant="headlineSmall" accessibilityRole="header">
        {me ? `Merhaba, ${me.fullName}` : 'Merhaba'}
      </Text>
      <BigButton mode="outlined" onPress={() => navigation.navigate('Settings')}>
        Ayarlar
      </BigButton>
    </Screen>
  );
}
