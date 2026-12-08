import { Alert, App, Button, Card, Descriptions, Form, Input, Radio, Select } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useRef, useState } from 'react';
import { ApiError } from '../../api/errors';
import { useGetHouseholdBalance } from '../../api/generated/endpoints/cari-hesap/cari-hesap';
import { useListHouseholds } from '../../api/generated/endpoints/haneler/haneler';
import { useRecordPayout } from '../../api/generated/endpoints/hakedis/hakedis';
import type { LedgerPaymentMethod } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { MoneyInput, moneyRule } from '../../components/MoneyInput';
import { parseMoney, type MoneyLimits } from '../../lib/moneyInput';
import { Money, SignedMoney } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { applyFieldErrors } from '../../lib/formErrors';
import { invalidateByPrefix } from '../../lib/queryHelpers';

const AMOUNT_LIMITS: MoneyLimits = { maxDecimals: 2, min: 0.01, max: 999_999_999.99 };

interface Values {
  householdId: string;
  amount: string;
  method: NonNullable<LedgerPaymentMethod>;
  description?: string;
}

const newRequestId = () => crypto.randomUUID();

export default function PayoutPage() {
  const [form] = Form.useForm<Values>();
  const client = useQueryClient();
  const { message } = App.useApp();
  const { hasPermission } = useAuth();
  const record = useRecordPayout();
  // Her form açılışında yeni requestId; hata sonrası aynı kalır (tekrar gönderim güvenli), başarıdan sonra yenilenir.
  const [requestId, setRequestId] = useState(newRequestId);
  const [search, setSearch] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<{ remaining: number | string; existed: boolean } | null>(null);
  const householdId = Form.useWatch('householdId', form);

  const households = useListHouseholds({ pageSize: 20, ...(search ? { search } : {}) });
  const canSeeBalance = hasPermission(P.LedgerView);
  const balance = useGetHouseholdBalance(householdId ?? '', {
    query: { enabled: !!householdId && canSeeBalance },
  });

  // Çift tıklama/çift submit: istek sürerken ikinci gönderim yok sayılır.
  const inFlight = useRef(false);

  const onFinish = async (values: Values) => {
    if (inFlight.current) return;
    const amount = parseMoney(values.amount, AMOUNT_LIMITS);
    if (!amount.ok) return;
    inFlight.current = true;
    setError(null);
    setDone(null);
    try {
      const result = await record.mutateAsync({
        data: {
          householdId: values.householdId,
          amount: amount.value,
          method: values.method,
          description: values.description?.trim() ? values.description.trim() : null,
          requestId,
        },
      });
      setDone({
        remaining: result.data.remainingBalance,
        existed: result.data.alreadyExisted,
      });
      void message.success(
        result.data.alreadyExisted
          ? 'Bu ödeme daha önce kaydedilmişti; tekrar yazılmadı.'
          : 'Ödeme kaydedildi.',
      );
      form.resetFields();
      setRequestId(newRequestId());
      await Promise.all([
        invalidateByPrefix(client, '/api/ledger'),
        invalidateByPrefix(client, '/api/settlement'),
      ]);
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    } finally {
      inFlight.current = false;
    }
  };

  return (
    <Card title="Çiftçiye ödeme kaydı" style={{ maxWidth: 640 }}>
      <Alert
        type="info"
        showIcon
        style={{ marginBottom: 16 }}
        title="Ödeme, hanenin şimdiki dönemdeki ödenecek (alacak) bakiyesini aşamaz. Kısmi ödeme yapılabilir. Veteriner ücreti bu deftere girmez."
      />
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      {done && (
        <Alert
          type="success"
          showIcon
          style={{ marginBottom: 16 }}
          title={
            <>
              {done.existed ? 'Ödeme daha önce kaydedilmişti. ' : 'Ödeme kaydedildi. '}
              Kalan bakiye: <SignedMoney value={done.remaining} strong />
            </>
          }
        />
      )}
      <Form<Values>
        form={form}
        layout="vertical"
        onFinish={onFinish}
        requiredMark={false}
        initialValues={{ method: 'Cash' }}
      >
        <Form.Item
          label="Hane"
          name="householdId"
          rules={[{ required: true, message: 'Hane seçin.' }]}
        >
          <Select
            showSearch={{ filterOption: false, onSearch: (v) => setSearch(v.trim()) }}
            placeholder="Üye no veya ad ile ara"
            loading={households.isPending}
            options={(households.data?.data.items ?? []).map((h) => ({
              value: h.id,
              label: `${h.memberNo} - ${h.displayName}`,
            }))}
            aria-label="Hane"
          />
        </Form.Item>
        {householdId && balance.data && (
          <Descriptions size="small" column={1} style={{ marginBottom: 16 }}>
            <Descriptions.Item label="Şimdiki dönem bakiyesi">
              <SignedMoney value={balance.data.data.current.closingBalance} strong />
            </Descriptions.Item>
            <Descriptions.Item label="Önceki ödemeler (bu dönem)">
              <Money value={balance.data.data.current.payouts} />
            </Descriptions.Item>
          </Descriptions>
        )}
        <Form.Item
          label="Tutar (TL)"
          name="amount"
          extra="En fazla 2 ondalık basamak."
          rules={[moneyRule(AMOUNT_LIMITS)]}
        >
          <MoneyInput limits={AMOUNT_LIMITS} aria-label="Tutar" />
        </Form.Item>
        <Form.Item label="Ödeme yöntemi" name="method">
          <Radio.Group
            options={[
              { value: 'Cash', label: 'Nakit' },
              { value: 'Bank', label: 'Banka' },
            ]}
          />
        </Form.Item>
        <Form.Item label="Açıklama" name="description">
          <Input maxLength={300} />
        </Form.Item>
        <Button type="primary" htmlType="submit" loading={record.isPending}>
          Ödemeyi kaydet
        </Button>
      </Form>
    </Card>
  );
}
