import { Alert, Card, DatePicker, Select, Space, Switch, Table, Tag, Typography } from 'antd';
import type { Dayjs } from 'dayjs';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import {
  useListAuditLogs,
  useListAuditOperations,
  useListUsers,
} from '../../api/generated/endpoints/kimlik-ve-yetki/kimlik-ve-yetki';
import { useListHouseholds } from '../../api/generated/endpoints/haneler/haneler';
import type { AuditLogDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { HOUSEHOLD_VIEW_ANY, USERS_ANY } from '../../auth/permissions';
import { describeError } from '../../lib/errorMessages';
import { formatDateTime, toNumber } from '../../lib/format';

const PAGE_SIZE = 20;

function AuditDetailsView({ log }: { log: AuditLogDto }) {
  const d = log.details;
  return (
    <Space orientation="vertical" size={4}>
      {log.note && <Typography.Text>Not: {log.note}</Typography.Text>}
      {log.targetUserName && (
        <Typography.Text>Hedef kullanıcı: {log.targetUserName}</Typography.Text>
      )}
      {d?.summary && <Typography.Text>{d.summary}</Typography.Text>}
      {d?.roles && d.roles.length > 0 && (
        <span>
          Roller:{' '}
          {d.roles.map((r) => (
            <Tag key={r.id} color={r.isFinancial ? 'gold' : undefined}>
              {r.name}
            </Tag>
          ))}
        </span>
      )}
      {d?.addedPermissions && d.addedPermissions.length > 0 && (
        <Typography.Text>Eklenen izinler: {d.addedPermissions.join(', ')}</Typography.Text>
      )}
      {d?.removedPermissions && d.removedPermissions.length > 0 && (
        <Typography.Text>Çıkarılan izinler: {d.removedPermissions.join(', ')}</Typography.Text>
      )}
      {log.changes.map((c) => (
        <div key={`${c.entity}-${c.key}`}>
          <Typography.Text strong>
            {c.entity} ({c.state})
          </Typography.Text>
          {c.fields.map((f) => (
            <div key={f.field}>
              {f.field}: {JSON.stringify(f.old)} → {JSON.stringify(f.new)}
            </div>
          ))}
          {c.personalFieldsChanged.length > 0 && (
            <div>Kişisel alan değişti (değer saklanmaz): {c.personalFieldsChanged.join(', ')}</div>
          )}
        </div>
      ))}
    </Space>
  );
}

function householdText(l: AuditLogDto): string {
  return l.onBehalfOfHouseholdName
    ? `${l.onBehalfOfHouseholdMemberNo ?? ''} ${l.onBehalfOfHouseholdName}`.trim()
    : 'Hane';
}

export default function AuditLogPage() {
  const { hasAnyPermission } = useAuth();
  const [page, setPage] = useState(1);
  const [operation, setOperation] = useState<string | undefined>();
  const [householdId, setHouseholdId] = useState<string | undefined>();
  const [selfApprovalOnly, setSelfApprovalOnly] = useState(false);
  const [householdSearch, setHouseholdSearch] = useState('');
  const [actorUserId, setActorUserId] = useState<string | undefined>();
  const [actorSearch, setActorSearch] = useState('');
  const [range, setRange] = useState<[Dayjs | null, Dayjs | null] | null>(null);

  const canPickActor = hasAnyPermission(USERS_ANY);
  const operations = useListAuditOperations();
  const users = useListUsers(
    { pageSize: 20, ...(actorSearch ? { search: actorSearch } : {}) },
    { query: { enabled: canPickActor } },
  );
  const canPickHousehold = hasAnyPermission(HOUSEHOLD_VIEW_ANY);
  const households = useListHouseholds(
    { pageSize: 20, ...(householdSearch ? { search: householdSearch } : {}) },
    { query: { enabled: canPickHousehold } },
  );
  const { data, isPending, error } = useListAuditLogs({
    page,
    pageSize: PAGE_SIZE,
    ...(operation ? { operation } : {}),
    ...(householdId ? { householdId } : {}),
    ...(selfApprovalOnly ? { selfApprovalOnly: true } : {}),
    ...(actorUserId ? { actorUserId } : {}),
    ...(range?.[0] ? { from: range[0].startOf('day').toISOString() } : {}),
    ...(range?.[1] ? { to: range[1].endOf('day').toISOString() } : {}),
  });

  const reset1 =
    <T,>(setter: (v: T) => void) =>
    (v: T) => {
      setter(v);
      setPage(1);
    };

  return (
    <Card title="İşlem kayıtları">
      <Space wrap style={{ marginBottom: 16 }}>
        <Select
          allowClear
          showSearch={{ optionFilterProp: 'label' }}
          placeholder="İşlem türü"
          style={{ width: 260 }}
          value={operation}
          onChange={reset1(setOperation)}
          options={(operations.data?.data ?? []).map((o) => ({ value: o.code, label: o.label }))}
        />
        {canPickHousehold && (
          <Select
            allowClear
            showSearch={{ filterOption: false, onSearch: setHouseholdSearch }}
            placeholder="Adına yapılan hane"
            style={{ width: 260 }}
            value={householdId}
            onChange={reset1(setHouseholdId)}
            loading={households.isFetching}
            options={(households.data?.data.items ?? []).map((h) => ({
              value: h.id,
              label: `${h.memberNo} - ${h.displayName}`,
            }))}
          />
        )}
        <span>
          <Switch checked={selfApprovalOnly} onChange={reset1(setSelfApprovalOnly)} /> Kendi
          talebini onayladı
        </span>
      </Space>
      <Space wrap style={{ marginBottom: 16, display: 'flex' }}>
        {canPickActor && (
          <Select
            allowClear
            showSearch={{ filterOption: false, onSearch: setActorSearch }}
            placeholder="İşlemi yapan"
            style={{ width: 220 }}
            value={actorUserId}
            onChange={reset1(setActorUserId)}
            loading={users.isFetching}
            options={(users.data?.data.items ?? []).map((u) => ({
              value: u.id,
              label: u.fullName,
            }))}
          />
        )}
        <DatePicker.RangePicker
          format="DD.MM.YYYY"
          placeholder={['Başlangıç', 'Bitiş']}
          value={range}
          onChange={(v) => {
            setRange(v);
            setPage(1);
          }}
        />
      </Space>
      {error && (
        <Alert type="error" showIcon message={describeError(error)} style={{ marginBottom: 16 }} />
      )}
      <Table<AuditLogDto>
        rowKey="id"
        loading={isPending}
        dataSource={data?.data.items ?? []}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: toNumber(data?.data.totalCount),
          showSizeChanger: false,
          onChange: setPage,
        }}
        expandable={{ expandedRowRender: (l) => <AuditDetailsView log={l} /> }}
        columns={[
          { title: 'Zaman', dataIndex: 'occurredAt', render: formatDateTime, width: 150 },
          {
            title: 'İşlem',
            render: (_, l) => l.operationLabel ?? l.operation,
          },
          { title: 'İşlemi yapan', dataIndex: 'actorName', render: (v: string | null) => v ?? '-' },
          {
            title: 'Adına yapılan hane',
            render: (_, l) =>
              l.onBehalfOfHouseholdId ? (
                canPickHousehold ? (
                  <Link to={`/haneler/${l.onBehalfOfHouseholdId}`}>{householdText(l)}</Link>
                ) : (
                  householdText(l)
                )
              ) : (
                '-'
              ),
          },
          {
            title: 'Sonuç',
            render: (_, l) => (
              <Space size={4} wrap>
                <Tag color={l.success ? 'green' : 'red'}>
                  {l.success ? 'Başarılı' : 'Başarısız'}
                </Tag>
                {l.isSelfApproval && <Tag color="purple">Kendi talebini onayladı</Tag>}
              </Space>
            ),
          },
        ]}
      />
    </Card>
  );
}
