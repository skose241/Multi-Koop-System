import { Alert, App, Button, Card, DatePicker, Form, Input } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import dayjs from 'dayjs';
import { useState } from 'react';
import { ApiError } from '../../api/errors';
import { useCreateCreditSale } from '../../api/generated/endpoints/alışveriş/alışveriş';
import type { CreditSaleResultDto } from '../../api/generated/model';
import { MoneyInput } from '../../components/MoneyInput';
import { describeError } from '../../lib/errorMessages';
import { formatDate } from '../../lib/format';
import { milkDateBounds } from '../../lib/milkDates';
import { parseMoney } from '../../lib/moneyInput';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { turkeyToday } from '../../lib/turkeyTime';
import { HouseholdSearchSelect, type HouseholdChoice } from '../milk/HouseholdSearchSelect';
import { useRequestSubmit } from '../vet/useRequestSubmit';
import { Money } from '../../components/Money';
import { SALE_LIMITS } from '../cash/cashMath';

/** Veresiye satış girişi. İstemci UUID'si form boyunca sabit; yalnızca başarıda ya da kimlik çakışmasında yenilenir. */
export function CreditSaleForm() {
  const client = useQueryClient();
  const { message } = App.useApp();
  const create = useCreateCreditSale();
  const submit = useRequestSubmit();
  // Satış tarihi bugün ya da en çok 2 gün öncesi (sunucudaki kural; son söz sunucuda).
  const bounds = milkDateBounds(false);
  const [household, setHousehold] = useState<HouseholdChoice | null>(null);
  const [date, setDate] = useState(turkeyToday());
  const [amount, setAmount] = useState('');
  const [receiptNo, setReceiptNo] = useState('');
  const [description, setDescription] = useState('');
  const [errors, setErrors] = useState<{ household?: string; amount?: string }>({});
  const [serverError, setServerError] = useState<string | null>(null);
  const [done, setDone] = useState<CreditSaleResultDto | null>(null);

  const onFinish = async () => {
    setServerError(null);
    setDone(null);
    const parsed = parseMoney(amount, SALE_LIMITS);
    const next = {
      household: household ? undefined : 'Hane seçin.',
      amount: parsed.ok ? undefined : parsed.error,
    };
    setErrors(next);
    if (!household || !parsed.ok) return;
    try {
      const result = await submit.run((clientId) =>
        create.mutateAsync({
          data: {
            clientId,
            householdId: household.id,
            amount: parsed.value,
            receiptNo: receiptNo.trim() === '' ? null : receiptNo.trim(),
            description: description.trim() === '' ? null : description.trim(),
            saleDate: date,
          },
        }),
      );
      if (!result) return; // başka bir gönderim sürüyor (çift Enter/tıklama)
      setDone(result.data);
      void message.success(
        result.data.alreadyExisted
          ? 'Bu satış daha önce zaten kaydedilmişti.'
          : 'Veresiye satış kaydedildi.',
      );
      submit.renew();
      setHousehold(null);
      setAmount('');
      setReceiptNo('');
      setDescription('');
      await Promise.all([
        invalidateByPrefix(client, '/api/shop'),
        invalidateByPrefix(client, '/api/ledger'),
      ]);
    } catch (e) {
      setServerError(describeError(e));
      if (e instanceof ApiError && e.code === 'client_id_conflict') setDone(null);
    }
  };

  return (
    <Card title="Veresiye satış gir" style={{ maxWidth: 720 }}>
      <Form layout="vertical" onFinish={() => void onFinish()} requiredMark={false}>
        <Form.Item
          label="Hane"
          validateStatus={errors.household ? 'error' : undefined}
          help={errors.household ?? 'Yalnızca aktif haneler seçilebilir.'}
        >
          <HouseholdSearchSelect value={household} onChange={setHousehold} />
        </Form.Item>
        <Form.Item
          label="Tutar (fiş toplamı)"
          validateStatus={errors.amount ? 'error' : undefined}
          help={errors.amount ?? 'Örnek: 1.250,50'}
        >
          <MoneyInput aria-label="Tutar" value={amount} onChange={setAmount} limits={SALE_LIMITS} />
        </Form.Item>
        <Form.Item label="Fiş no" extra="Aynı hanede aynı fiş numarası ikinci kez girilemez.">
          <Input
            aria-label="Fiş no"
            style={{ width: 240 }}
            maxLength={50}
            value={receiptNo}
            onChange={(e) => setReceiptNo(e.target.value)}
          />
        </Form.Item>
        <Form.Item label="Açıklama">
          <Input
            aria-label="Açıklama"
            maxLength={300}
            value={description}
            onChange={(e) => setDescription(e.target.value)}
          />
        </Form.Item>
        <Form.Item
          label="Satış tarihi"
          extra="Bugün ya da en çok 2 gün öncesi. Daha eski tarihli satışı muhasebe girer."
        >
          <DatePicker
            allowClear={false}
            format="DD.MM.YYYY"
            value={dayjs(date)}
            disabledDate={(d) => {
              const day = d.format('YYYY-MM-DD');
              return day > bounds.max || (bounds.min !== null && day < bounds.min);
            }}
            onChange={(d) => {
              if (d) setDate(d.format('YYYY-MM-DD'));
            }}
            aria-label="Satış tarihi"
          />
        </Form.Item>
        {serverError && (
          <Alert type="error" showIcon title={serverError} style={{ marginBottom: 16 }} />
        )}
        {done && (
          <Alert
            type={done.alreadyExisted ? 'info' : 'success'}
            showIcon
            style={{ marginBottom: 16 }}
            title={
              done.alreadyExisted
                ? 'Bu satış daha önce zaten kaydedilmişti; ikinci kez yazılmadı.'
                : 'Satış kaydedildi.'
            }
            description={
              <span>
                {done.sale.memberNo} · {done.sale.householdName} ·{' '}
                <Money value={done.sale.amount} /> · {formatDate(done.sale.saleDate)}
              </span>
            }
          />
        )}
        <Button type="primary" htmlType="submit" loading={submit.pending}>
          Kaydet
        </Button>
      </Form>
    </Card>
  );
}
