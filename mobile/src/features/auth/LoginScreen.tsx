import { zodResolver } from '@hookform/resolvers/zod';
import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useRef } from 'react';
import { useForm } from 'react-hook-form';
import { Text } from 'react-native-paper';
import { tokenStorage } from '../../api/tokenStorage';
import { useLogin } from '../../api/generated/endpoints/giriş/giriş';
import { useAuth } from '../../auth/AuthContext';
import { BigButton, LinkButton } from '../../components/BigButton';
import { FormTextField, type FieldHandle } from '../../components/FormTextField';
import { useNotice } from '../../components/useNotice';
import { Notice } from '../../components/Notice';
import { Screen } from '../../components/Screen';
import type { AuthStackParamList } from '../../navigation/types';
import { describeAuthError, type AuthErrorInfo } from './authErrors';
import { loginSchema, type LoginValues } from './schemas';
import { useSubmitGuard } from './useSubmitGuard';

type Props = NativeStackScreenProps<AuthStackParamList, 'Login'>;

export default function LoginScreen({ navigation }: Props) {
  const { signIn, loginNotice } = useAuth();
  const login = useLogin();
  const guard = useSubmitGuard();
  const [error, setError, tick] = useNotice<AuthErrorInfo>();
  const pinRef = useRef<FieldHandle>(null);
  const { control, handleSubmit, resetField, formState } = useForm<LoginValues>({
    resolver: zodResolver(loginSchema),
    defaultValues: { nationalId: '', pin: '' },
  });

  const onSubmit = handleSubmit((values) =>
    guard(async () => {
      setError(null);
      try {
        // Tanınan cihaz belirteci varsa gönderilir (cihaz tanınırsa kilit kuralları hesap sahibini etkilemez).
        const deviceToken = await tokenStorage.getDevice().catch(() => null);
        const response = await login.mutateAsync({
          data: { nationalId: values.nationalId, pin: values.pin, deviceToken },
        });
        await signIn(response.data);
      } catch (e) {
        setError(describeAuthError(e, 'login'));
        resetField('pin');
      }
    }),
  );

  return (
    <Screen scrollToTopKey={tick}>
      <Text variant="headlineSmall" accessibilityRole="header">
        Giriş
      </Text>
      {loginNotice && !error && <Notice kind="info">{loginNotice}</Notice>}
      {error && <Notice kind="error">{error.message}</Notice>}
      <FormTextField
        control={control}
        name="nationalId"
        label="TC kimlik no"
        digitsOnly
        maxLength={11}
        keyboardType="number-pad"
        returnKeyType="next"
        onSubmitEditing={() => pinRef.current?.focus()}
      />
      <FormTextField
        control={control}
        name="pin"
        label="PIN (6 haneli)"
        digitsOnly
        secret
        maxLength={6}
        keyboardType="number-pad"
        returnKeyType="done"
        inputRef={pinRef}
        onSubmitEditing={() => void onSubmit()}
      />
      <BigButton loading={formState.isSubmitting} onPress={() => void onSubmit()}>
        Giriş yap
      </BigButton>
      <LinkButton onPress={() => navigation.navigate('OtpPin')}>
        İlk giriş / PIN&apos;imi unuttum
      </LinkButton>
    </Screen>
  );
}
