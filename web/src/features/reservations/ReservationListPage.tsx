import { PlusOutlined } from '@ant-design/icons';
import { Alert, Button, Card, DatePicker, Select, Space, Switch } from 'antd';
import { useState } from 'react';
import {
  useListReservationResources,
  useListReservations,
} from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import type { ReservationStatus, ResourceKind } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { toNumber } from '../../lib/format';
import { HouseholdSearchSelect, type HouseholdChoice } from '../milk/HouseholdSearchSelect';
import { useRequestSubmit } from '../vet/useRequestSubmit';
import { useReservationAccess } from './access';
import { CreateReservationModal } from './CreateReservationModal';
import { KIND_OPTIONS, STATUS_OPTIONS } from './labels';
import { PoolsAlert } from './PoolsAlert';
import { ReservationTable } from './ReservationTable';

const PAGE_SIZE = 20;

/** Onay bekleyenler ve tüm rezervasyonlar: tür, durum, kaynak, hane, tarih, "sınır aşıldı" ve "kendi talebini onayladı" süzgeçleri. */
export default function ReservationListPage() {
  const access = useReservationAccess();
  const [kind, setKind] = useState<ResourceKind | undefined>(undefined);
  const [status, setStatus] = useState<ReservationStatus | undefined>(undefined);
  const [resourceId, setResourceId] = useState<string | undefined>(undefined);
  const [household, setHousehold] = useState<HouseholdChoice | null>(null);
  const [range, setRange] = useState<[string, string] | null>(null);
  const [pendingOnly, setPendingOnly] = useState(true);
  const [exceededOnly, setExceededOnly] = useState(false);
  const [selfOnly, setSelfOnly] = useState(false);
  const [page, setPage] = useState(1);
  const [creating, setCreating] = useState(false);
  // Talep kimliği pencere kapansa da korunur (yanıtı kaybolan talep aynı kimlikle tekrar gönderilir).
  const submit = useRequestSubmit();

  const resources = useListReservationResources({ includeInactive: true });
  const resourceList = resources.data?.data ?? [];
  const params = {
    page,
    pageSize: PAGE_SIZE,
    ...(kind ? { kind } : {}),
    ...(status ? { status } : {}),
    ...(resourceId ? { resourceId } : {}),
    ...(household ? { householdId: household.id } : {}),
    ...(range ? { from: range[0], to: range[1] } : {}),
    ...(pendingOnly ? { pendingOnly: true } : {}),
    ...(exceededOnly ? { exceededOnly: true } : {}),
    ...(selfOnly ? { selfApprovedOnly: true } : {}),
  };
  // Ekran açık kalırsa yeni talepler görünsün, süresi düşenlerin "Onayla" düğmesi kalmasın.
  const list = useListReservations(params, { query: { refetchInterval: 60_000 } });
  const reset = () => setPage(1);

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <PoolsAlert />
      <Card
        title="Rezervasyon talepleri"
        extra={
          access.canRequestAny && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>
              Çiftçi adına talep aç
            </Button>
          )
        }
      >
        {access.readOnly && (
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            title="Bu ekranı yalnızca görüntüleyebilirsiniz; talep, onay ve kullanım işlemleri çalışanlar tarafından yapılır."
          />
        )}
        <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
          <Space wrap>
            <Select<ResourceKind>
              allowClear
              placeholder="Tür"
              aria-label="Tür"
              style={{ width: 150 }}
              value={kind}
              options={KIND_OPTIONS}
              onChange={(v) => {
                setKind(v);
                setResourceId(undefined);
                reset();
              }}
            />
            <Select<ReservationStatus>
              allowClear
              placeholder="Durum"
              aria-label="Durum"
              style={{ width: 170 }}
              value={status}
              disabled={pendingOnly}
              options={STATUS_OPTIONS}
              onChange={(v) => {
                setStatus(v);
                reset();
              }}
            />
            <Select
              allowClear
              placeholder="Kuyu / makine"
              aria-label="Kaynak"
              style={{ width: 200 }}
              value={resourceId}
              options={resourceList
                .filter((x) => !kind || x.kind === kind)
                .map((x) => ({ value: x.id, label: x.name }))}
              onChange={(v) => {
                setResourceId(v);
                reset();
              }}
            />
            <HouseholdSearchSelect
              value={household}
              onChange={(h) => {
                setHousehold(h);
                reset();
              }}
              placeholder="Haneye göre süz"
              ariaLabel="Hane süzgeci"
            />
            <DatePicker.RangePicker
              format="DD.MM.YYYY"
              aria-label="Tarih aralığı"
              onChange={(v) => {
                setRange(
                  v && v[0] && v[1] ? [v[0].format('YYYY-MM-DD'), v[1].format('YYYY-MM-DD')] : null,
                );
                reset();
              }}
            />
          </Space>
          <Space wrap size="large">
            <Space size={4}>
              <Switch
                checked={pendingOnly}
                aria-label="Yalnızca onay bekleyenler"
                onChange={(v) => {
                  setPendingOnly(v);
                  if (v) setStatus(undefined);
                  reset();
                }}
              />
              Yalnızca onay bekleyenler
            </Space>
            <Space size={4}>
              <Switch
                checked={exceededOnly}
                aria-label="Sınırı aşılanlar"
                onChange={(v) => {
                  setExceededOnly(v);
                  reset();
                }}
              />
              Yalnızca &quot;sınır aşıldı&quot;
            </Space>
            <Space size={4}>
              <Switch
                checked={selfOnly}
                aria-label="Kendi talebini onaylayanlar"
                onChange={(v) => {
                  setSelfOnly(v);
                  reset();
                }}
              />
              Yalnızca &quot;kendi talebini onayladı&quot;
            </Space>
          </Space>
          {list.error && <Alert type="error" showIcon title={describeError(list.error)} />}
          <ReservationTable
            items={list.data?.data.items ?? []}
            loading={list.isPending}
            resources={resourceList}
            emptyText={pendingOnly ? 'Onay bekleyen talep yok' : 'Rezervasyon yok'}
            pagination={{
              current: page,
              pageSize: PAGE_SIZE,
              total: toNumber(list.data?.data.totalCount),
              showSizeChanger: false,
              onChange: setPage,
            }}
          />
        </Space>
      </Card>
      <CreateReservationModal open={creating} submit={submit} onClose={() => setCreating(false)} />
    </Space>
  );
}
