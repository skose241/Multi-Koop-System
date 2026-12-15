import { PlusOutlined } from '@ant-design/icons';
import { Alert, Button, Card, DatePicker, Select, Space, Switch, Table, Tag } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useListAdvanceRequests } from '../../api/generated/endpoints/avans/avans';
import type { AdvanceRequestDto, AdvanceStatus } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDateTime, toNumber } from '../../lib/format';
import { HouseholdSearchSelect, type HouseholdChoice } from '../milk/HouseholdSearchSelect';
import { useRequestSubmit } from '../vet/useRequestSubmit';
import { lastPayableDayLabel } from './advanceDates';
import { ADVANCE_STATUS_OPTIONS, AdvanceStatusTag, SelfApprovedTag } from './labels';
import { RequestAdvanceModal } from './RequestAdvanceModal';

const PAGE_SIZE = 20;

/** Avans talepleri: durum / "kendi talebini onayladı" / hane / tarih süzgeçleri ve yeni talep. */
export default function AdvanceListPage() {
  const { hasPermission, hasAnyPermission } = useAuth();
  const canRequest = hasAnyPermission([P.AdvanceRequest, P.AdvanceRequestOwn]);
  const canFilterSelf = hasPermission(P.AdvanceApprove);
  const [status, setStatus] = useState<AdvanceStatus | undefined>(undefined);
  const [openOnly, setOpenOnly] = useState(false);
  const [selfOnly, setSelfOnly] = useState(false);
  const [household, setHousehold] = useState<HouseholdChoice | null>(null);
  const [range, setRange] = useState<[string, string] | null>(null);
  const [page, setPage] = useState(1);
  const [requesting, setRequesting] = useState(false);
  // Talep kimliği pencere kapansa da korunur (yanıtı kaybolan talep aynı kimlikle tekrar gönderilir).
  const submit = useRequestSubmit();

  const list = useListAdvanceRequests({
    page,
    pageSize: PAGE_SIZE,
    ...(status ? { status } : {}),
    ...(openOnly ? { openOnly: true } : {}),
    ...(selfOnly ? { selfApprovedOnly: true } : {}),
    ...(household ? { householdId: household.id } : {}),
    ...(range ? { from: range[0], to: range[1] } : {}),
  });
  const reset = () => setPage(1);

  return (
    <Card
      title="Avans talepleri"
      extra={
        canRequest && (
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setRequesting(true)}>
            Yeni talep
          </Button>
        )
      }
    >
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        <Space wrap>
          <Select<AdvanceStatus>
            allowClear
            placeholder="Durum"
            aria-label="Durum"
            style={{ width: 200 }}
            value={status}
            options={ADVANCE_STATUS_OPTIONS}
            onChange={(v) => {
              setStatus(v);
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
            aria-label="Talep tarihi aralığı"
            onChange={(v) => {
              setRange(
                v && v[0] && v[1] ? [v[0].format('YYYY-MM-DD'), v[1].format('YYYY-MM-DD')] : null,
              );
              reset();
            }}
          />
          <Space size={4}>
            <Switch
              checked={openOnly}
              aria-label="Yalnızca açık talepler"
              onChange={(v) => {
                setOpenOnly(v);
                reset();
              }}
            />
            Yalnızca açık (beklemede / onaylı)
          </Space>
          {canFilterSelf && (
            <Space size={4}>
              <Switch
                checked={selfOnly}
                aria-label="Kendi talebini onaylayanlar"
                onChange={(v) => {
                  setSelfOnly(v);
                  reset();
                }}
              />
              Yalnızca "kendi talebini onayladı"
            </Space>
          )}
        </Space>
        {list.error && <Alert type="error" showIcon title={describeError(list.error)} />}
        <Table<AdvanceRequestDto>
          rowKey="id"
          size="small"
          loading={list.isPending}
          dataSource={list.data?.data.items ?? []}
          locale={{ emptyText: 'Avans talebi yok' }}
          scroll={{ x: 'max-content' }}
          pagination={{
            current: page,
            pageSize: PAGE_SIZE,
            total: toNumber(list.data?.data.totalCount),
            showSizeChanger: false,
            onChange: setPage,
          }}
          columns={[
            {
              title: 'Hane',
              render: (_, r) => `${r.memberNo} · ${r.householdName}`,
            },
            { title: 'Tutar', align: 'right', render: (_, r) => <Money value={r.amount} /> },
            {
              title: 'Durum',
              render: (_, r) => (
                <Space size={4} wrap>
                  <AdvanceStatusTag request={r} />
                  <SelfApprovedTag request={r} />
                </Space>
              ),
            },
            {
              title: 'Talep',
              render: (_, r) => (
                <Space orientation="vertical" size={0}>
                  <span>
                    {r.requestedByName ?? '-'}{' '}
                    {r.requestedOnBehalf && <Tag color="purple">Çiftçi adına</Tag>}
                  </span>
                  <span style={{ color: '#8c8c8c' }}>{formatDateTime(r.requestedAt)}</span>
                </Space>
              ),
            },
            {
              title: 'Karar',
              render: (_, r) =>
                r.decidedByName ? (
                  <Space orientation="vertical" size={0}>
                    <span>{r.decidedByName}</span>
                    <span style={{ color: '#8c8c8c' }}>{formatDateTime(r.decidedAt)}</span>
                  </Space>
                ) : (
                  '-'
                ),
            },
            {
              title: 'Son ödeme günü',
              render: (_, r) =>
                r.status === 'Approved' ? (lastPayableDayLabel(r.expiresAt) ?? '-') : '-',
            },
            {
              title: '',
              render: (_, r) => <Link to={`/avans/${r.id}`}>Ayrıntı</Link>,
            },
          ]}
        />
      </Space>
      <RequestAdvanceModal open={requesting} submit={submit} onClose={() => setRequesting(false)} />
    </Card>
  );
}
