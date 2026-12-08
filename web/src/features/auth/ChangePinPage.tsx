import { App, Alert, Button, Card, Form } from 'antd';
import { useState } from 'react';
import { useChangePin } from '../../api/generated/endpoints/giriş/giriş';
import { useAuth } from '../../auth/AuthContext';
import { describeAuthError, type AuthErrorInfo } from './authErrors';
import { PIN_RULES, PinInput, PinRulesHint } from './PinFields';

interface Values {
  currentPin: string;
  newPin: string;
  confirmPin: string;
}

export default function ChangePinPage() {
  const { signIn } = useAuth();
  const { message } = App.useApp();
  const changePin = useChangePin();
  const [error, setError] = useState<AuthErrorInfo | null>(null);
  const [form] = Form.useForm<Values>();

  const onFinish = async (values: Values) => {
    setError(null);
    try {
      const response = await changePin.mutateAsync({
        data: { currentPin: values.currentPin, newPin: values.newPin, deviceToken: null },
      });
      // Diğer oturumlar kapanır; sunucu bu oturum için yeni belirteç verir.
      await signIn(response.data);
      form.resetFields();
      void message.success("PIN'iniz değiştirildi.");
    } catch (e) {
      const info = describeAuthError(e, 'change-pin');
      setError(info);
      const fields = [
        info.currentPinError && { name: 'currentPin' as const, errors: [info.currentPinError] },
        info.newPinError && { name: 'newPin' as const, errors: [info.newPinError] },
      ].filter((f) => !!f);
      if (fields.length > 0) form.setFields(fields);
    }
  };

  return (
    <Card title="PIN değiştir" style={{ maxWidth: 480 }}>
      <Form<Values> form={form} layout="vertical" onFinish={onFinish} requiredMark={false}>
        {error && (
          <Alert type="error" showIcon style={{ marginBottom: 16 }} message={error.message} />
        )}
        <Form.Item label="Mevcut PIN" name="currentPin" rules={PIN_RULES}>
          <PinInput autoComplete="current-password" />
        </Form.Item>
        <Form.Item label="Yeni PIN" name="newPin" rules={PIN_RULES}>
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
        <Button type="primary" htmlType="submit" loading={changePin.isPending}>
          PIN&apos;i değiştir
        </Button>
      </Form>
    </Card>
  );
}
