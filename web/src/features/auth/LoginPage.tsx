import { Alert, Button, Form } from 'antd';
import { useState } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { useLogin } from '../../api/generated/endpoints/giriş/giriş';
import { useAuth } from '../../auth/AuthContext';
import { AuthLayout } from './AuthLayout';
import { describeAuthError, type AuthErrorInfo } from './authErrors';
import { NATIONAL_ID_RULES, NationalIdInput, PIN_RULES, PinInput } from './PinFields';

interface Values {
  nationalId: string;
  pin: string;
}

export default function LoginPage() {
  const { signIn } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const login = useLogin();
  const [error, setError] = useState<AuthErrorInfo | null>(null);

  const onFinish = async (values: Values) => {
    setError(null);
    try {
      const response = await login.mutateAsync({
        data: { nationalId: values.nationalId, pin: values.pin, deviceToken: null },
      });
      await signIn(response.data);
      const from = (location.state as { from?: string } | null)?.from;
      navigate(from && from !== '/giris' ? from : '/', { replace: true });
    } catch (e) {
      setError(describeAuthError(e, 'login'));
    }
  };

  return (
    <AuthLayout title="Giriş">
      <Form<Values> layout="vertical" onFinish={onFinish} requiredMark={false}>
        {error && (
          <Alert
            type="error"
            showIcon
            style={{ marginBottom: 16 }}
            message={error.message}
            description={
              error.suggestForgotPin ? (
                <Link to="/giris/ilk-giris">PIN&apos;imi unuttum / İlk giriş</Link>
              ) : undefined
            }
          />
        )}
        <Form.Item label="TC kimlik no" name="nationalId" rules={NATIONAL_ID_RULES}>
          <NationalIdInput />
        </Form.Item>
        <Form.Item label="PIN (6 haneli)" name="pin" rules={PIN_RULES}>
          <PinInput autoComplete="current-password" />
        </Form.Item>
        <Button type="primary" htmlType="submit" block loading={login.isPending}>
          Giriş yap
        </Button>
        <div style={{ textAlign: 'center', marginTop: 16 }}>
          <Link to="/giris/ilk-giris">İlk giriş / PIN&apos;imi unuttum</Link>
        </div>
      </Form>
    </AuthLayout>
  );
}
