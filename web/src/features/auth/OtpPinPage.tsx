import { Alert, Button, Form, Input } from 'antd';
import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useRequestOtp, useVerifyOtpAndSetPin } from '../../api/generated/endpoints/giriş/giriş';
import { useAuth } from '../../auth/AuthContext';
import { AuthLayout } from './AuthLayout';
import { describeAuthError, type AuthErrorInfo } from './authErrors';
import { NATIONAL_ID_RULES, NationalIdInput, PIN_RULES, PinInput, PinRulesHint } from './PinFields';

interface RequestValues {
  nationalId: string;
  phone: string;
}
interface VerifyValues {
  code: string;
  newPin: string;
  confirmPin: string;
}

/** İlk giriş ve "PIN'imi unuttum" aynı akıştır: TC + telefon -> SMS kodu -> yeni PIN. */
export default function OtpPinPage() {
  const { signIn } = useAuth();
  const navigate = useNavigate();
  const requestOtp = useRequestOtp();
  const verify = useVerifyOtpAndSetPin();
  const [step, setStep] = useState<'request' | 'verify'>('request');
  const [nationalId, setNationalId] = useState('');
  const [validMinutes, setValidMinutes] = useState<number | null>(null);
  const [error, setError] = useState<AuthErrorInfo | null>(null);
  const [verifyForm] = Form.useForm<VerifyValues>();

  const onRequest = async (values: RequestValues) => {
    setError(null);
    try {
      const response = await requestOtp.mutateAsync({ data: values });
      setNationalId(values.nationalId);
      setValidMinutes(Number(response.data.validMinutes));
      setStep('verify');
    } catch (e) {
      setError(describeAuthError(e, 'otp-request'));
    }
  };

  const onVerify = async (values: VerifyValues) => {
    setError(null);
    try {
      const response = await verify.mutateAsync({
        data: { nationalId, code: values.code, newPin: values.newPin },
      });
      await signIn(response.data);
      navigate('/', { replace: true });
    } catch (e) {
      const info = describeAuthError(e, 'otp-verify');
      setError(info);
      if (info.newPinError) verifyForm.setFields([{ name: 'newPin', errors: [info.newPinError] }]);
    }
  };

  if (step === 'request') {
    return (
      <AuthLayout title="İlk giriş / PIN'imi unuttum">
        <Form<RequestValues> layout="vertical" onFinish={onRequest} requiredMark={false}>
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            message="TC kimlik numaranızı ve kooperatife kayıtlı telefon numaranızı girin. Bilgiler kayıtlıysa telefonunuza tek kullanımlık bir kod SMS ile gönderilir."
          />
          {error && (
            <Alert type="error" showIcon style={{ marginBottom: 16 }} message={error.message} />
          )}
          <Form.Item label="TC kimlik no" name="nationalId" rules={NATIONAL_ID_RULES}>
            <NationalIdInput />
          </Form.Item>
          <Form.Item
            label="Telefon"
            name="phone"
            rules={[
              { required: true, message: 'Telefon zorunludur.' },
              { pattern: /^[+\d\s()-]{10,17}$/, message: 'Geçerli bir telefon numarası girin.' },
            ]}
          >
            <Input inputMode="tel" placeholder="05xx xxx xx xx" autoComplete="tel" />
          </Form.Item>
          <Button type="primary" htmlType="submit" block loading={requestOtp.isPending}>
            Kod gönder
          </Button>
          <div style={{ textAlign: 'center', marginTop: 16 }}>
            <Link to="/giris">Girişe dön</Link>
          </div>
        </Form>
      </AuthLayout>
    );
  }

  return (
    <AuthLayout title="Kodu girin ve yeni PIN belirleyin">
      <Form<VerifyValues>
        form={verifyForm}
        layout="vertical"
        onFinish={onVerify}
        requiredMark={false}
      >
        <Alert
          type="info"
          showIcon
          style={{ marginBottom: 16 }}
          message={`Bilgileriniz kayıtlıysa telefonunuza SMS gönderildi${
            validMinutes ? ` (kod ${validMinutes} dakika geçerlidir)` : ''
          }. SMS gelmediyse bilgilerinizi kontrol edip yeniden isteyebilirsiniz.`}
        />
        {error && (
          <Alert type="error" showIcon style={{ marginBottom: 16 }} message={error.message} />
        )}
        <Form.Item
          label="SMS kodu"
          name="code"
          rules={[
            { required: true, message: 'Kod zorunludur.' },
            { pattern: /^\d{6}$/, message: 'Kod 6 haneli olmalıdır.' },
          ]}
        >
          <Input maxLength={6} inputMode="numeric" autoComplete="one-time-code" />
        </Form.Item>
        <Form.Item label="Yeni PIN (6 haneli)" name="newPin" rules={PIN_RULES}>
          <PinInput autoComplete="new-password" />
        </Form.Item>
        <Form.Item
          label="Yeni PIN (tekrar)"
          name="confirmPin"
          dependencies={['newPin']}
          rules={[
            { required: true, message: 'PIN tekrarı zorunludur.' },
            ({ getFieldValue }) => ({
              validator: (_, value: string) =>
                !value || getFieldValue('newPin') === value
                  ? Promise.resolve()
                  : Promise.reject(new Error("PIN'ler eşleşmiyor.")),
            }),
          ]}
        >
          <PinInput autoComplete="new-password" />
        </Form.Item>
        <PinRulesHint />
        <Button type="primary" htmlType="submit" block loading={verify.isPending}>
          PIN&apos;i kaydet ve giriş yap
        </Button>
        <div style={{ textAlign: 'center', marginTop: 16 }}>
          <Button
            type="link"
            onClick={() => {
              setStep('request');
              setError(null);
            }}
          >
            Kodu tekrar iste
          </Button>
        </div>
      </Form>
    </AuthLayout>
  );
}
