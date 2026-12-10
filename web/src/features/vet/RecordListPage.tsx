import { PlusOutlined } from '@ant-design/icons';
import {
  Alert,
  Button,
  Card,
  DatePicker,
  Select,
  Space,
  Statistic,
  Switch,
  Table,
  Tag,
} from 'antd';
import dayjs from 'dayjs';
import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useListVetRecords } from '../../api/generated/endpoints/veteriner/veteriner';
import type { VetPaymentStatus, VetRecordSummaryDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDateTime, toNumber } from '../../lib/format';
import { AnimalSearchSelect, type AnimalChoice } from './AnimalSearchSelect';
import { MoneyStat } from './MoneyStat';
import { PAYMENT_STATUSES, PaymentStatusTag } from './labels';
import { PartyLabel } from './PartyLabel';
import { PartySelect, type PartyChoice } from './PartySelect';

const PAGE_SIZE = 20;

/** İşlemlerim: tarih aralığı, müşteri, hayvan ve ödeme durumu süzgeçleri; toplamlar sunucudan. */
export default function RecordListPage() {
  const { hasPermission } = useAuth();
  const [params] = useSearchParams();
  const [range, setRange] = useState<[string, string] | null>(null);
  const [party, setParty] = useState<PartyChoice | null>(null);
  const [animal, setAnimal] = useState<AnimalChoice | null>(null);
  const [status, setStatus] = useState<VetPaymentStatus | undefined>(
    (PAYMENT_STATUSES.find((s) => s.value === params.get('odeme'))?.value as
      VetPaymentStatus | undefined) ?? undefined,
  );
  const [cancelled, setCancelled] = useState(false);
  const [page, setPage] = useState(1);
  const reset = () => setPage(1);

  const { data, isPending, error } = useListVetRecords({
    page,
    pageSize: PAGE_SIZE,
    ...(range ? { from: range[0], to: range[1] } : {}),
    ...(party?.kind === 'Household' ? { householdId: party.id } : {}),
    ...(party?.kind === 'Customer' ? { customerId: party.id } : {}),
    ...(animal ? { animalId: animal.id } : {}),
    ...(status ? { paymentStatus: status } : {}),
    ...(cancelled ? { includeCancelled: true } : {}),
  });
  const totals = data?.data.totals;

  return (
    <Card
      title="İşlemlerim"
      extra={
        hasPermission(P.VetRecordsManage) && (
          <Link to="/veteriner/islemler/yeni">
            <Button type="primary" icon={<PlusOutlined />}>
              Yeni işlem
            </Button>
          </Link>
        )
      }
    >
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <Space wrap align="start">
          <DatePicker.RangePicker
            format="DD.MM.YYYY"
            aria-label="Tarih aralığı"
            value={range ? [dayjs(range[0]), dayjs(range[1])] : null}
            onChange={(v) => {
              setRange(
                v?.[0] && v[1] ? [v[0].format('YYYY-MM-DD'), v[1].format('YYYY-MM-DD')] : null,
              );
              reset();
            }}
          />
          <Select
            allowClear
            style={{ width: 170 }}
            placeholder="Ödeme durumu"
            aria-label="Ödeme durumu"
            options={PAYMENT_STATUSES}
            value={status}
            onChange={(v: VetPaymentStatus | undefined) => {
              setStatus(v);
              reset();
            }}
          />
          <AnimalSearchSelect
            value={animal}
            onChange={(a) => {
              setAnimal(a);
              reset();
            }}
          />
          <span>
            <Switch
              checked={cancelled}
              aria-label="İptal edilenler dahil"
              onChange={(v) => {
                setCancelled(v);
                reset();
              }}
            />{' '}
            İptal edilenler dahil
          </span>
        </Space>
        <div>
          <div style={{ marginBottom: 4, color: '#8c8c8c' }}>Müşteri süzgeci</div>
          <PartySelect
            value={party}
            onChange={(p) => {
              setParty(p);
              reset();
            }}
          />
        </div>
        {error && <Alert type="error" showIcon title={describeError(error)} />}
        {totals && (
          <Space size="large" wrap data-testid="totals">
            <Statistic title="İşlem sayısı" value={toNumber(totals.count)} />
            <MoneyStat title="Hizmet" value={totals.serviceTotal} />
            <MoneyStat title="İlaç" value={totals.medicineTotal} />
            <MoneyStat title="Toplam" value={totals.total} />
            <MoneyStat title="Tahsil edilen" value={totals.paid} />
            <MoneyStat title="Kalan" value={totals.outstanding} />
          </Space>
        )}
        <Table<VetRecordSummaryDto>
          rowKey="id"
          loading={isPending}
          dataSource={data?.data.records.items ?? []}
          locale={{ emptyText: 'İşlem bulunamadı' }}
          scroll={{ x: 'max-content' }}
          pagination={{
            current: page,
            pageSize: PAGE_SIZE,
            total: toNumber(data?.data.records.totalCount),
            showSizeChanger: false,
            onChange: setPage,
          }}
          columns={[
            { title: 'Tarih', render: (_, r) => formatDateTime(r.performedAt) },
            { title: 'Müşteri', render: (_, r) => <PartyLabel party={r.customer} /> },
            {
              title: 'Hayvanlar',
              render: (_, r) => r.animalTags.map((t) => <Tag key={t}>{t}</Tag>),
            },
            { title: 'Açıklama', dataIndex: 'description', ellipsis: true, width: 240 },
            { title: 'Tutar', align: 'right', render: (_, r) => <Money value={r.total} /> },
            { title: 'Ödenen', align: 'right', render: (_, r) => <Money value={r.paidAmount} /> },
            { title: 'Kalan', align: 'right', render: (_, r) => <Money value={r.outstanding} /> },
            {
              title: 'Durum',
              render: (_, r) =>
                r.status === 'Cancelled' ? (
                  <Tag>İptal edildi</Tag>
                ) : (
                  <PaymentStatusTag status={r.paymentStatus} />
                ),
            },
            {
              title: '',
              render: (_, r) => <Link to={`/veteriner/islemler/${r.id}`}>Ayrıntı</Link>,
            },
          ]}
        />
      </Space>
    </Card>
  );
}
