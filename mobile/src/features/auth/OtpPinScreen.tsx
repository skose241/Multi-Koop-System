import { zodResolver } from '@hookform/resolvers/zod';
import { usePreventRemove } from '@react-navigation/native';
import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useEffect, useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { Text } from 'react-native-paper';
import { useRequestOtp, useVerifyOtpAndSetPin } from '../../api/generated/endpoints/giriş/giriş';
import { useAuth } from '../../auth/AuthContext';
import { BigButton, LinkButton } from '../../components/BigButton';
import { FormTextField, type FieldHandle } from '../../components/FormTextField';
import { Notice } from '../../components/Notice';
import { Screen } from '../../components/Screen';
import { useNotice } from '../../components/useNotice';
import { OTP_RESEND_COOLDOWN_SECONDS } from '../../lib/constants';
import type { AuthStackParamList } from '../../navigation/types';
import { describeAuthError, type AuthErrorInfo } from './authErrors';
import { PinRulesHint } from './PinRulesHint';
import {
  otpRequestSchema,
  otpVerifySchema,
  type OtpRequestValues,
  type OtpVerifyValues,
} from './schemas';
import { useSubmitGuard } from './useSubmitGuard';

type Props = NativeStackScreenProps<AuthStackParamList, 'OtpPin'>;

/** Saniye sayacı: `start(n)` ile başlar, 0'a inince durur. */
function useCountdown() {
  const [seconds, setSeconds] = useState(0);
  useEffect(() => {
    if (seconds <= 0) return;
    const t = setTimeout(() => setSeconds((s) => s - 1), 1000);
    return () => clearTimeout(t);
  }, [seconds]);
  return { seconds, start: setSeconds };
}

/** Kod isteği hangi kişiye ait: TC + telefon (yalnızca rakamlar). Değişirse eski istek bu kişi için kullanılmaz. */
const identityKey = (v: { nationalId: string; phone: string }) =>
  `${v.nationalId}|${v.phone.replace(/\D/g, '')}`;

/** İlk giriş ve "PIN'imi unuttum" aynı akıştır: TC + telefon -> SMS kodu -> yeni PIN. */
export default function OtpPinScreen({ navigation }: Props) {
  const { signIn } = useAuth();
  const requestOtp = useRequestOtp();
  const verify = useVerifyOtpAndSetPin();
  const guard = useSubmitGuard();
  const cooldown = useCountdown();
  const [step, setStep] = useState<'request' | 'verify'>('request');
  /** Kodun istendiği kişi; ikinci adımda yalnızca bu kişi için doğrulama yapılır. */
  const [requested, setRequested] = useState<OtpRequestValues | null>(null);
  /** Bekleme süresi hangi kişi için işliyor. */
  const [cooldownKey, setCooldownKey] = useState<string | null>(null);
  const [validMinutes, setValidMinutes] = useState<number | null>(null);
  const [error, setError, tick] = useNotice<AuthErrorInfo>();
  const [resent, setResent] = useState(false);
  const phoneRef = useRef<FieldHandle>(null);
  const newPinRef = useRef<FieldHandle>(null);
  const confirmRef = useRef<FieldHandle>(null);

  const requestForm = useForm<OtpRequestValues>({
    resolver: zodResolver(otpRequestSchema),
    defaultValues: { nationalId: '', phone: '' },
  });
  const verifyForm = useForm<OtpVerifyValues>({
    resolver: zodResolver(otpVerifySchema),
    defaultValues: { code: '', newPin: '', confirmPin: '' },
  });

  const currentKey = identityKey(useWatch({ control: requestForm.control }) as OtpRequestValues);
  const sameAsRequested = requested !== null && identityKey(requested) === currentKey;
  const waiting = cooldown.seconds > 0 && cooldownKey === currentKey;

  // Android geri tuşu, kenar hareketi ve başlıktaki geri oku: ikinci adımda önce birinci adıma döner.
  usePreventRemove(step === 'verify', () => {
    setStep('request');
    setError(null);
  });

  const sendCode = (values: OtpRequestValues, isResend: boolean) =>
    guard(async () => {
      setError(null);
      try {
        const response = await requestOtp.mutateAsync({ data: values });
        if (!requested || identityKey(requested) !== identityKey(values)) {
          verifyForm.reset(); // başka kişi: eski kod/PIN girişleri taşınmaz
        }
        setRequested(values);
        setCooldownKey(identityKey(values));
        setValidMinutes(Number(response.data.validMinutes));
        cooldown.start(OTP_RESEND_COOLDOWN_SECONDS);
        setResent(isResend);
        setStep('verify');
      } catch (e) {
        setError(describeAuthError(e, 'otp-request'));
      }
    });

  const onRequest = requestForm.handleSubmit((values) => sendCode(values, false));

  const onVerify = verifyForm.handleSubmit((values) =>
    guard(async () => {
      if (!requested) return;
      setError(null);
      try {
        const response = await verify.mutateAsync({
          data: { nationalId: requested.nationalId, code: values.code, newPin: values.newPin },
        });
        await signIn(response.data);
      } catch (e) {
        const info = describeAuthError(e, 'otp-verify');
        setError(info);
        if (info.newPinError) verifyForm.setError('newPin', { message: info.newPinError });
        verifyForm.resetField('confirmPin');
      }
    }),
  );

  if (step === 'request') {
    return (
      <Screen scrollToTopKey={tick}>
        <Text variant="headlineSmall" accessibilityRole="header">
          İlk giriş / PIN&apos;imi unuttum
        </Text>
        <Notice kind="info">
          TC kimlik numaranızı ve kooperatife kayıtlı telefon numaranızı girin. Bilgiler kayıtlıysa
          telefonunuza SMS ile bir kod gönderilir.
        </Notice>
        {error && <Notice kind="error">{error.message}</Notice>}
        <FormTextField
          control={requestForm.control}
          name="nationalId"
          label="TC kimlik no"
          digitsOnly
          maxLength={11}
          keyboardType="number-pad"
          returnKeyType="next"
          onSubmitEditing={() => phoneRef.current?.focus()}
        />
        <FormTextField
          control={requestForm.control}
          name="phone"
          label="Telefon (05xx xxx xx xx)"
          keyboardType="phone-pad"
          autoComplete="tel"
          maxLength={17}
          returnKeyType="done"
          inputRef={phoneRef}
          onSubmitEditing={() => void onRequest()}
        />
        <BigButton
          loading={requestForm.formState.isSubmitting}
          disabled={waiting}
          onPress={() => void onRequest()}
        >
          {waiting ? `Yeni kod için ${cooldown.seconds} sn bekleyin` : 'Kod gönder'}
        </BigButton>
        {sameAsRequested && <LinkButton onPress={() => setStep('verify')}>Kodum var</LinkButton>}
        <LinkButton onPress={() => navigation.goBack()}>Girişe dön</LinkButton>
      </Screen>
    );
  }

  return (
    <Screen scrollToTopKey={tick}>
      <Text variant="headlineSmall" accessibilityRole="header">
        Kodu girin, yeni PIN belirleyin
      </Text>
      <Notice kind="info">
        {`Bilgileriniz kayıtlıysa telefonunuza SMS gönderildi${
          validMinutes ? ` (kod ${validMinutes} dakika geçerlidir)` : ''
        }. SMS gelmediyse bilgilerinizi kontrol edip yeniden isteyebilirsiniz.`}
      </Notice>
      {resent && !error && <Notice kind="info">Kod yeniden istendi.</Notice>}
      {error && <Notice kind="error">{error.message}</Notice>}
      <FormTextField
        control={verifyForm.control}
        name="code"
        label="SMS kodu (6 haneli)"
        digitsOnly
        maxLength={6}
        keyboardType="number-pad"
        autoComplete="sms-otp"
        returnKeyType="next"
        onSubmitEditing={() => newPinRef.current?.focus()}
      />
      <FormTextField
        control={verifyForm.control}
        name="newPin"
        label="Yeni PIN (6 haneli)"
        digitsOnly
        secret
        maxLength={6}
        keyboardType="number-pad"
        returnKeyType="next"
        inputRef={newPinRef}
        onSubmitEditing={() => confirmRef.current?.focus()}
      />
      <FormTextField
        control={verifyForm.control}
        name="confirmPin"
        label="Yeni PIN (tekrar)"
        digitsOnly
        secret
        maxLength={6}
        keyboardType="number-pad"
        returnKeyType="done"
        inputRef={confirmRef}
        onSubmitEditing={() => void onVerify()}
      />
      <PinRulesHint />
      <BigButton loading={verifyForm.formState.isSubmitting} onPress={() => void onVerify()}>
        PIN&apos;i kaydet ve giriş yap
      </BigButton>
      <LinkButton
        disabled={cooldown.seconds > 0 || requestOtp.isPending || !requested}
        onPress={() => requested && void sendCode(requested, true)}
      >
        {cooldown.seconds > 0
          ? `Yeni kod için ${cooldown.seconds} sn bekleyin`
          : 'Kodu tekrar iste'}
      </LinkButton>
      <LinkButton
        onPress={() => {
          setStep('request');
          setError(null);
        }}
      >
        Bilgileri değiştir
      </LinkButton>
    </Screen>
  );
}
