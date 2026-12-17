import { Alert, App, Button, Card, DatePicker, Form, Input } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import dayjs from 'dayjs';
import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ApiError } from '../../api/errors';
import { useCreateCreditSale } from '../../api/generated/endpoints/alışveriş/alışveriş';
import { useListPeriods } from '../../api/generated/endpoints/hakedis/hakedis';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import type { CreditSaleResultDto } from '../../api/generated/model';
import { MoneyInput } from '../../components/MoneyInput';
import { describeError } from '../../lib/errorMessages';
import { formatDate } from '../../lib/format';
import { parseMoney } from '../../lib/moneyInput';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { turkeyToday } from '../../lib/turkeyTime';
import { HouseholdSearchSelect, type HouseholdChoice } from '../milk/HouseholdSearchSelect';
import { saleDateBounds } from './saleDates';
import { useRequestSubmit } from '../vet/useRequestSubmit';
import { Money } from '../../components/Money';
import { SALE_LIMITS } from '../cash/cashMath';

/** Veresiye satış girişi. İstemci UUID'si form boyunca sabit; yalnızca başarıda ya da kimlik çakışmasında yenilenir. */
export function CreditSaleForm() {
  const client = useQueryClient();
  const { message } = App.useApp();
  const create = useCreateCreditSale();
  const submit = useRequestSubmit();
  const { hasPermission } = useAuth();
  // Kasiyer: bugün ya da en çok 2 gün öncesi. Muhasebe (Credit.Sale.CreateAnyDate): açık dönem içinde geriye sınırsız.
  // Son söz sunucuda (kapalı dönemdeki tarih 409 period_closed).
  const anyDate = hasPermission(P.CreditSaleCreateAnyDate);
  const periods = useListPeriods({ query: { enabled: anyDate } });
  const openStart =
    (periods.data?.data ?? [])
      .filter((p) => p.period.status === 'Open')
      .map((p) => p.period.startDate)
      .sort()[0] ?? null;
  const bounds = saleDateBounds(anyDate, openStart);
  const [household, setHousehold] = useState<HouseholdChoice | null>(null);
  const [date, setDate] = useState(turkeyToday());
  const [dateTouched, setDateTouched] = useState(false);
  const [amount, setAmount] = useState('');
  const [receiptNo, setReceiptNo] = useState('');
  const [description, setDescription] = useState('');
  const [errors, setErrors] = useState<{ household?: string; amount?: string; receiptNo?: string }>(
    {},
  );
  const [serverError, setServerError] = useState<unknown>(null);

  // Sayfa gece yarısından sonra açık kalırsa varsayılan tarih bayat kalmasın (kullanıcı elle seçtiyse dokunulmaz).
  useEffect(() => {
    const refresh = () => {
      if (!dateTouched) setDate(turkeyToday());
    };
    window.addEventListener('focus', refresh);
    document.addEventListener('visibilitychange', refresh);
    return () => {
      window.removeEventListener('focus', refresh);
      document.removeEventListener('visibilitychange', refresh);
    };
  }, [dateTouched]);
  const [done, setDone] = useState<CreditSaleResultDto | null>(null);

  const onFinish = async () => {
    setServerError(null);
    setDone(null);
    const parsed = parseMoney(amount, SALE_LIMITS);
    const next = {
      household: household ? undefined : 'Hane seçin.',
      amount: parsed.ok ? undefined : parsed.error,
      receiptNo: receiptNo.trim() === '' ? 'Fiş no girin.' : undefined,
    };
    setErrors(next);
    if (!household || !parsed.ok || next.receiptNo) return;
    try {
      const result = await submit.run((clientId) =>
        create.mutateAsync({
          data: {
            clientId,
            householdId: household.id,
            amount: parsed.value,
            receiptNo: receiptNo.trim(),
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
      setDateTouched(false);
      setDate(turkeyToday());
      setHousehold(null);
      setAmount('');
      setReceiptNo('');
      setDescription('');
      await Promise.all([
        invalidateByPrefix(client, '/api/shop'),
        invalidateByPrefix(client, '/api/ledger'),
      ]);
    } catch (e) {
      setServerError(e);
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
        <Form.Item
          label="Fiş no"
          validateStatus={errors.receiptNo ? 'error' : undefined}
          help={
            errors.receiptNo ??
            'Örnek: 1712-01. Aynı hanede aynı fiş numarası ikinci kez girilemez.'
          }
        >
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
          extra={
            anyDate
              ? 'Açık dönem içindeki herhangi bir geçmiş tarih seçilebilir.'
              : 'Bugün ya da en çok 2 gün öncesi. Daha eski tarihli satışı muhasebe girer.'
          }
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
              if (d) {
                setDate(d.format('YYYY-MM-DD'));
                setDateTouched(true);
              }
            }}
            aria-label="Satış tarihi"
          />
        </Form.Item>
        {serverError != null && (
          <Alert
            type="error"
            showIcon
            style={{ marginBottom: 16 }}
            title={describeError(serverError)}
            description={
              serverError instanceof ApiError && serverError.existingSaleId ? (
                <Link to={`/veresiye?satis=${serverError.existingSaleId}`}>
                  Mevcut satışı göster
                </Link>
              ) : undefined
            }
          />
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
