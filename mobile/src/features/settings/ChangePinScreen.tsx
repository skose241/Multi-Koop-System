import { zodResolver } from '@hookform/resolvers/zod';
import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useRef, useState } from 'react';
import { ApiError } from '../../api/errors';
import { useForm } from 'react-hook-form';
import { tokenStorage } from '../../api/tokenStorage';
import { useChangePin } from '../../api/generated/endpoints/giriş/giriş';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { FormTextField, type FieldHandle } from '../../components/FormTextField';
import { useNotice } from '../../components/useNotice';
import { Notice } from '../../components/Notice';
import { Screen } from '../../components/Screen';
import { describeAuthError, SessionStorageError, type AuthErrorInfo } from '../auth/authErrors';
import { PinRulesHint } from '../auth/PinRulesHint';
import { changePinSchema, type ChangePinValues } from '../auth/schemas';
import { useSubmitGuard } from '../auth/useSubmitGuard';
import type { AppStackParamList } from '../../navigation/types';

type Props = NativeStackScreenProps<AppStackParamList, 'ChangePin'>;

export default function ChangePinScreen({ navigation }: Props) {
  const { replaceTokens, signOut } = useAuth();
  const changePin = useChangePin();
  const guard = useSubmitGuard();
  const [error, setError, tick] = useNotice<AuthErrorInfo>();
  const [done, setDone] = useState(false);
  const newRef = useRef<FieldHandle>(null);
  const confirmRef = useRef<FieldHandle>(null);
  const {
    control,
    handleSubmit,
    reset,
    setError: setFieldError,
    formState,
  } = useForm<ChangePinValues>({
    resolver: zodResolver(changePinSchema),
    defaultValues: { currentPin: '', newPin: '', confirmPin: '' },
  });

  const onSubmit = handleSubmit((values) =>
    guard(async () => {
      setError(null);
      setDone(false);
      try {
        const deviceToken = await tokenStorage.getDevice().catch(() => null);
        const response = await changePin.mutateAsync({
          data: { currentPin: values.currentPin, newPin: values.newPin, deviceToken },
        });
        // Diğer oturumlar kapanır; sunucu bu oturum için yeni belirteçler (ve yeni cihaz belirteci) verir.
        await replaceTokens(response.data);
        reset();
        setDone(true);
      } catch (e) {
        if (e instanceof SessionStorageError) {
          // PIN değişti ama yeni belirteçler telefona yazılamadı; sunucu eski oturumları kapattı.
          await signOut({
            force: true,
            notice: "PIN'iniz değişti. Yeni PIN ile tekrar giriş yapın.",
          });
          return;
        }
        if (e instanceof ApiError && e.isNetworkError) {
          // Yanıt ağda kaybolmuş olabilir: sonuç belirsiz.
          setError({
            message:
              "Bağlantı koptu; PIN'iniz değişmiş olabilir. Emin olmak için çıkış yapıp önce yeni PIN ile girmeyi deneyin, olmazsa eski PIN'inizle girin.",
          });
          return;
        }
        const info = describeAuthError(e, 'change-pin');
        setError(info);
        if (info.currentPinError) setFieldError('currentPin', { message: info.currentPinError });
        if (info.newPinError) setFieldError('newPin', { message: info.newPinError });
      }
    }),
  );

  return (
    <Screen scrollToTopKey={tick}>
      {done && <Notice kind="info">PIN&apos;iniz değiştirildi.</Notice>}
      {error && <Notice kind="error">{error.message}</Notice>}
      <FormTextField
        control={control}
        name="currentPin"
        label="Şimdiki PIN"
        digitsOnly
        secret
        maxLength={6}
        keyboardType="number-pad"
        returnKeyType="next"
        onSubmitEditing={() => newRef.current?.focus()}
      />
      <FormTextField
        control={control}
        name="newPin"
        label="Yeni PIN (6 haneli)"
        digitsOnly
        secret
        maxLength={6}
        keyboardType="number-pad"
        returnKeyType="next"
        inputRef={newRef}
        onSubmitEditing={() => confirmRef.current?.focus()}
      />
      <FormTextField
        control={control}
        name="confirmPin"
        label="Yeni PIN (tekrar)"
        digitsOnly
        secret
        maxLength={6}
        keyboardType="number-pad"
        returnKeyType="done"
        inputRef={confirmRef}
        onSubmitEditing={() => void onSubmit()}
      />
      <PinRulesHint />
      <BigButton loading={formState.isSubmitting} onPress={() => void onSubmit()}>
        PIN&apos;i değiştir
      </BigButton>
      {done && (
        <BigButton mode="outlined" onPress={() => navigation.goBack()}>
          Tamam
        </BigButton>
      )}
    </Screen>
  );
}
