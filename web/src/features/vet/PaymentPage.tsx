import { useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Button,
  Card,
  DatePicker,
  Input,
  Radio,
  Select,
  Space,
  Statistic,
  Switch,
  Table,
  Typography,
  App,
  Tag,
} from 'antd';
import dayjs from 'dayjs';
import { useRef, useState } from 'react';
import { ApiError } from '../../api/errors';
import { Link, useLocation } from 'react-router-dom';
import {
  useCancelVetPayment,
  useGetVetBalance,
  useListVetPayments,
  useRecordVetPayment,
} from '../../api/generated/endpoints/veteriner/veteriner';
import type {
  VetPaymentDto,
  VetPaymentMethod,
  VetPaymentResultDto,
  VetRecordSummaryDto,
} from '../../api/generated/model';
import { Money } from '../../components/Money';
import { MoneyInput } from '../../components/MoneyInput';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatDateTime, toNumber } from '../../lib/format';
import { parseMoney } from '../../lib/moneyInput';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { WALL_FORMAT, turkeyNowWall, turkeyWallToIso } from '../../lib/turkeyTime';
import { PAYMENT_METHODS, paymentMethodLabel } from './labels';
import { MoneyStat } from './MoneyStat';
import { PartyLabel } from './PartyLabel';
import { PartySelect, type PartyChoice } from './PartySelect';
import { ReasonModal } from './ReasonModal';
import { useRequestSubmit } from './useRequestSubmit';
import { PAYMENT_LIMITS, centsToText, priceToText, toCents } from './vetMath';

type Mode = 'auto' | 'manual';

/** Ödeme al + ödeme listesi. */
export default function PaymentPage() {
  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <PaymentForm />
      <PaymentList />
    </Space>
  );
}

function PaymentForm() {
  const location = useLocation();
  const client = useQueryClient();
  const initial = (location.state as { party?: PartyChoice } | null)?.party ?? null;
  const [party, setParty] = useState<PartyChoice | null>(initial);
  const [amount, setAmount] = useState('');
  const [mode, setMode] = useState<Mode>('auto');
  const [manual, setManual] = useState<Record<string, string>>({});
  const [method, setMethod] = useState<VetPaymentMethod>('Cash');
  const [note, setNote] = useState('');
  const [wall, setWall] = useState(turkeyNowWall);
  const [amountError, setAmountError] = useState<string | null>(null);
  const [allocError, setAllocError] = useState<string | null>(null);
  const [serverError, setServerError] = useState<string | null>(null);
  const [done, setDone] = useState<VetPaymentResultDto | null>(null);
  const record = useRecordVetPayment();
  const submit = useRequestSubmit();
  const [wallTouched, setWallTouched] = useState(false);
  const [conflict, setConflict] = useState(false);
  // Dokunulmamış zaman ilk gönderimde sabitlenir; yeniden denemeler aynı değeri taşır.
  const pinnedWall = useRef<string | null>(null);

  const balance = useGetVetBalance(
    {
      ...(party?.kind === 'Household' ? { householdId: party.id } : {}),
      ...(party?.kind === 'Customer' ? { customerId: party.id } : {}),
    },
    { query: { enabled: party !== null } },
  );
  const open = balance.data?.data.openRecords ?? [];

  const reset = () => {
    setAmount('');
    setManual({});
    setNote('');
    setWall(turkeyNowWall());
    setWallTouched(false);
    pinnedWall.current = null;
  };

  const onSubmit = async () => {
    setServerError(null);
    setAmountError(null);
    setAllocError(null);
    setDone(null);
    setConflict(false);
    if (!party) {
      setAmountError('Müşteri seçin.');
      return;
    }
    const parsed = parseMoney(amount, PAYMENT_LIMITS);
    if (!parsed.ok) {
      setAmountError(parsed.error);
      return;
    }
    let allocations: { recordId: string; amount: string }[] | null = null;
    if (mode === 'manual') {
      const rows: { recordId: string; amount: string; cents: bigint }[] = [];
      for (const r of open) {
        const text = manual[r.id]?.trim();
        if (!text) continue;
        const p = parseMoney(text, { maxDecimals: 2, min: 0.01 });
        if (!p.ok) {
          setAllocError(`${formatDate(r.performedAt)} işlemi: ${p.error}`);
          return;
        }
        const cents = toCents(p.value)!;
        if (cents > (toCents(String(r.outstanding)) ?? 0n)) {
          setAllocError(`${formatDate(r.performedAt)} işlemine kalan borçtan fazla dağıtılamaz.`);
          return;
        }
        rows.push({ recordId: r.id, amount: p.value, cents });
      }
      const sum = rows.reduce((a, r) => a + r.cents, 0n);
      const target = toCents(parsed.value)!;
      if (rows.length === 0 || sum !== target) {
        setAllocError(
          `Dağıtılan toplam (${centsToText(sum)} TL) ödeme tutarına (${centsToText(target)} TL) eşit olmalı.`,
        );
        return;
      }
      allocations = rows.map(({ recordId, amount: a }) => ({ recordId, amount: a }));
    }
    try {
      const res = await submit.run((requestId) =>
        record.mutateAsync({
          data: {
            requestId,
            householdId: party.kind === 'Household' ? party.id : null,
            customerId: party.kind === 'Customer' ? party.id : null,
            amount: parsed.value,
            paidAt: turkeyWallToIso(wallTouched ? wall : (pinnedWall.current ??= turkeyNowWall())),
            method,
            note: note.trim() === '' ? null : note.trim(),
            allocations,
          },
        }),
      );
      if (!res) return;
      await invalidateByPrefix(client, '/api/vet');
      setDone(res.data);
      submit.renew();
      reset();
    } catch (e) {
      setServerError(describeError(e));
      setConflict(e instanceof ApiError && e.code === 'client_id_conflict');
    }
  };

  return (
    <Card title="Ödeme al" style={{ maxWidth: 1000 }}>
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        {done && (
          <Alert
            type="success"
            showIcon
            closable
            title={
              done.alreadyExisted
                ? 'Bu ödeme daha önce zaten kaydedilmişti; yeni kayıt oluşturulmadı.'
                : 'Ödeme kaydedildi.'
            }
            description={
              <ul style={{ margin: 0, paddingLeft: 18 }}>
                {done.payment.allocations.map((a) => (
                  <li key={a.recordId}>
                    <Link to={`/veteriner/islemler/${a.recordId}`}>
                      {formatDate(a.recordPerformedAt)} · {a.recordDescription}
                    </Link>
                    : <Money value={a.amount} />
                  </li>
                ))}
              </ul>
            }
          />
        )}
        {serverError && (
          <Alert
            type="error"
            showIcon
            title={serverError}
            description={
              conflict && (
                <a href="#alinan-odemeler">
                  Alınan ödemeler listesinde önceki denemenin kaydedilip kaydedilmediğini kontrol
                  edin
                </a>
              )
            }
          />
        )}
        <PartySelect
          value={party}
          onChange={(p) => {
            setParty(p);
            setManual({});
            setDone(null);
          }}
        />
        {party && (
          <>
            {balance.error && <Alert type="error" showIcon title={describeError(balance.error)} />}
            {balance.data && (
              <Space size="large" wrap>
                <MoneyStat title="Toplam işlem" value={balance.data.data.balance.billed} />
                <MoneyStat title="Ödenen" value={balance.data.data.balance.paid} />
                <MoneyStat title="Açık borç" value={balance.data.data.balance.outstanding} />
              </Space>
            )}
            <Table<VetRecordSummaryDto>
              rowKey="id"
              size="small"
              loading={balance.isPending}
              pagination={false}
              dataSource={open}
              locale={{ emptyText: 'Açık işlem yok; ödeme alınacak borç bulunmuyor.' }}
              title={() => <strong>Açık işlemler (en eskiden)</strong>}
              columns={[
                { title: 'Tarih', render: (_, r) => formatDateTime(r.performedAt) },
                { title: 'Açıklama', dataIndex: 'description', ellipsis: true },
                { title: 'Tutar', align: 'right', render: (_, r) => <Money value={r.total} /> },
                {
                  title: 'Kalan',
                  align: 'right',
                  render: (_, r) => <Money value={r.outstanding} />,
                },
                ...(mode === 'manual'
                  ? [
                      {
                        title: 'Dağıtılacak',
                        render: (_: unknown, r: VetRecordSummaryDto) => (
                          <Space.Compact>
                            <MoneyInput
                              size="small"
                              width={110}
                              aria-label={`Dağıtılacak (${formatDate(r.performedAt)} ${r.description})`}
                              limits={{ maxDecimals: 2, min: 0.01 }}
                              value={manual[r.id] ?? ''}
                              onChange={(v) => setManual((m) => ({ ...m, [r.id]: v }))}
                            />
                            <Button
                              size="small"
                              aria-label={`Kalanın tamamı (${formatDate(r.performedAt)} ${r.description})`}
                              onClick={() =>
                                setManual((m) => ({
                                  ...m,
                                  [r.id]: priceToText(r.outstanding),
                                }))
                              }
                            >
                              Tamamı
                            </Button>
                          </Space.Compact>
                        ),
                      },
                    ]
                  : []),
              ]}
            />
          </>
        )}
        <div>
          <label style={{ fontWeight: 500 }}>Alınan tutar</label>
          <div>
            <MoneyInput
              aria-label="Alınan tutar"
              limits={PAYMENT_LIMITS}
              value={amount}
              onChange={setAmount}
            />{' '}
            TL
          </div>
          {amountError && <div style={{ color: '#cf1322', fontSize: 12 }}>{amountError}</div>}
        </div>
        <div>
          <label style={{ fontWeight: 500 }}>Dağıtım</label>
          <div>
            <Radio.Group
              value={mode}
              onChange={(e) => setMode(e.target.value as Mode)}
              options={[
                { value: 'auto', label: 'Otomatik (en eski işlemden başlayarak)' },
                { value: 'manual', label: 'Elle (işlem bazında)' },
              ]}
            />
          </div>
          <Typography.Text type="secondary">
            Ödeme tamamen açık işlemlere dağıtılır; fazla ödeme (alacak bakiyesi) kabul edilmez.
          </Typography.Text>
          {allocError && <div style={{ color: '#cf1322', fontSize: 12 }}>{allocError}</div>}
        </div>
        <Space wrap align="start">
          <div>
            <label style={{ fontWeight: 500, display: 'block' }}>Ödeme şekli</label>
            <Select
              style={{ width: 160 }}
              aria-label="Ödeme şekli"
              options={PAYMENT_METHODS}
              value={method}
              onChange={setMethod}
            />
          </div>
          <div>
            <label style={{ fontWeight: 500, display: 'block' }}>
              Ödeme zamanı (Türkiye saati)
            </label>
            <DatePicker
              showTime={{ format: 'HH:mm' }}
              format="DD.MM.YYYY HH:mm"
              allowClear={false}
              aria-label="Ödeme zamanı"
              value={dayjs(wall, WALL_FORMAT)}
              onChange={(d) => {
                if (d) {
                  setWall(d.format(WALL_FORMAT));
                  setWallTouched(true);
                }
              }}
            />
          </div>
        </Space>
        <div>
          <label style={{ fontWeight: 500 }}>Not</label>
          <Input.TextArea
            rows={2}
            maxLength={300}
            showCount
            aria-label="Not"
            value={note}
            onChange={(e) => setNote(e.target.value)}
          />
        </div>
        <div>
          <Button type="primary" loading={submit.pending} onClick={() => void onSubmit()}>
            Ödemeyi kaydet
          </Button>
        </div>
      </Space>
    </Card>
  );
}

const PAGE_SIZE = 20;

function PaymentList() {
  const client = useQueryClient();
  const { message } = App.useApp();
  const [page, setPage] = useState(1);
  const [cancelled, setCancelled] = useState(false);
  const [party, setParty] = useState<PartyChoice | null>(null);
  const [toCancel, setToCancel] = useState<VetPaymentDto | null>(null);
  const cancel = useCancelVetPayment();
  const { data, isPending, error } = useListVetPayments({
    page,
    pageSize: PAGE_SIZE,
    ...(party?.kind === 'Household' ? { householdId: party.id } : {}),
    ...(party?.kind === 'Customer' ? { customerId: party.id } : {}),
    ...(cancelled ? { includeCancelled: true } : {}),
  });

  return (
    <Card title="Alınan ödemeler" id="alinan-odemeler">
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <Space wrap align="start">
          <PartySelect
            value={party}
            onChange={(p) => {
              setParty(p);
              setPage(1);
            }}
          />
          <span>
            <Switch
              checked={cancelled}
              aria-label="İptal edilen ödemeler dahil"
              onChange={(v) => {
                setCancelled(v);
                setPage(1);
              }}
            />{' '}
            İptal edilenler dahil
          </span>
        </Space>
        {error && <Alert type="error" showIcon title={describeError(error)} />}
        {data && (
          <Space size="large">
            <Statistic title="Ödeme sayısı" value={toNumber(data.data.totals.count)} />
            <MoneyStat title="Toplam tutar" value={data.data.totals.amount} />
          </Space>
        )}
        <Table<VetPaymentDto>
          rowKey="id"
          loading={isPending}
          dataSource={data?.data.payments.items ?? []}
          locale={{ emptyText: 'Ödeme bulunamadı' }}
          scroll={{ x: 'max-content' }}
          pagination={{
            current: page,
            pageSize: PAGE_SIZE,
            total: toNumber(data?.data.payments.totalCount),
            showSizeChanger: false,
            onChange: setPage,
          }}
          columns={[
            { title: 'Tarih', render: (_, p) => formatDateTime(p.paidAt) },
            { title: 'Müşteri', render: (_, p) => <PartyLabel party={p.customer} /> },
            { title: 'Tutar', align: 'right', render: (_, p) => <Money value={p.amount} /> },
            { title: 'Şekil', render: (_, p) => paymentMethodLabel(p.method) },
            { title: 'Not', dataIndex: 'note', ellipsis: true },
            {
              title: 'Dağıtım',
              render: (_, p) =>
                p.allocations.map((a) => (
                  <div key={a.recordId}>
                    <Link to={`/veteriner/islemler/${a.recordId}`}>
                      {formatDate(a.recordPerformedAt)}
                    </Link>
                    : <Money value={a.amount} />
                  </div>
                )),
            },
            {
              title: 'Durum',
              render: (_, p) =>
                p.isCancelled ? (
                  <span>
                    <Tag>İptal edildi</Tag>
                    {p.cancelReason && <div style={{ fontSize: 12 }}>{p.cancelReason}</div>}
                  </span>
                ) : (
                  <Tag color="green">Geçerli</Tag>
                ),
            },
            {
              title: '',
              render: (_, p) =>
                p.isCancelled ? null : (
                  <Button size="small" danger onClick={() => setToCancel(p)}>
                    İptal et
                  </Button>
                ),
            },
          ]}
        />
      </Space>
      <ReasonModal
        open={toCancel !== null}
        title="Ödemeyi iptal et"
        okText="Ödemeyi iptal et"
        danger
        onClose={() => setToCancel(null)}
        info={
          <Alert
            type="warning"
            showIcon
            title="Ödeme tek parça iptal edilir; dağıtıldığı işlemlerin ödenen tutarı geri düşer. İptal edilen ödeme silinmez, gerekçesiyle saklanır."
          />
        }
        onSubmit={async (reason) => {
          if (!toCancel) return;
          await cancel.mutateAsync({ id: toCancel.id, data: { reason } });
          await invalidateByPrefix(client, '/api/vet');
          void message.success('Ödeme iptal edildi.');
        }}
      />
    </Card>
  );
}
