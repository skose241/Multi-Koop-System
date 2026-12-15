import { Alert, App, Button, Card, Space, Table, Tag } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import {
  useListPeriods,
  usePrepareSettlement,
} from '../../api/generated/endpoints/hakedis/hakedis';
import type { PeriodListItemDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { ADVANCE_SETTINGS_ANY, P } from '../../auth/permissions';
import { describeError } from '../../lib/errorMessages';
import { periodLabel } from '../../lib/period';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { AdvanceSettingsCard } from '../advance/AdvanceSettingsCard';
import { PeriodSettingsCard } from './PeriodSettingsCard';

export function runStatusTag(item: Pick<PeriodListItemDto, 'runStatus' | 'runRevision'>) {
  if (item.runStatus === 'Approved') return <Tag color="green">Onaylandı</Tag>;
  if (item.runStatus === 'Draft')
    return <Tag color="blue">Taslak (revizyon {String(item.runRevision)})</Tag>;
  return <Tag>Taslak hazırlanmadı</Tag>;
}

export default function PeriodsPage() {
  const { hasPermission, hasAnyPermission } = useAuth();
  const canPrepare = hasPermission(P.SettlementPrepare);
  const client = useQueryClient();
  const { message } = App.useApp();
  const { data, isPending, error } = useListPeriods();
  const prepare = usePrepareSettlement({
    mutation: {
      onSuccess: async () => {
        void message.success('Hakediş taslağı hazırlandı.');
        await invalidateByPrefix(client, '/api/settlement');
      },
      onError: (e) => void message.error(describeError(e)),
    },
  });

  const periods = data?.data ?? [];
  const overdue = periods.filter((p) => p.hasEnded && p.period.status === 'Open');

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      {overdue.length > 0 && (
        <Alert
          type="warning"
          showIcon
          title="Kapatılmamış önceki dönem var"
          description={`Süresi bitmiş ancak hakedişi onaylanıp kapatılmamış dönem: ${overdue.map((p) => periodLabel(p.period)).join(', ')}. Devir zinciri bozulmasın diye dönemler sırayla kapatılır.`}
        />
      )}
      <PeriodSettingsCard />
      {hasAnyPermission(ADVANCE_SETTINGS_ANY) && <AdvanceSettingsCard />}
      <Card title="Dönemler ve hakediş">
        {error && (
          <Alert type="error" showIcon title={describeError(error)} style={{ marginBottom: 16 }} />
        )}
        <Table<PeriodListItemDto>
          rowKey={(r) => r.period.id}
          loading={isPending}
          dataSource={periods}
          pagination={{ pageSize: 12, showSizeChanger: false }}
          locale={{ emptyText: 'Henüz dönem oluşmamış' }}
          columns={[
            { title: 'Dönem', render: (_, r) => periodLabel(r.period) },
            {
              title: 'Durum',
              render: (_, r) => (
                <Space size={4} wrap>
                  <Tag color={r.period.status === 'Open' ? 'green' : 'default'}>
                    {r.period.status === 'Open' ? 'Açık' : 'Kapalı'}
                  </Tag>
                  {r.isCurrent && <Tag color="blue">Şimdiki</Tag>}
                  {r.hasEnded && <Tag>Bitti</Tag>}
                </Space>
              ),
            },
            { title: 'Hakediş', render: (_, r) => runStatusTag(r) },
            {
              title: '',
              render: (_, r) => (
                <Space>
                  <Link to={`/donemler/${r.period.id}`}>
                    <Button size="small">Hakediş</Button>
                  </Link>
                  {canPrepare && r.period.status === 'Open' && (
                    <Button
                      size="small"
                      loading={prepare.isPending && prepare.variables?.periodId === r.period.id}
                      onClick={() => prepare.mutate({ periodId: r.period.id })}
                    >
                      {r.runStatus === 'Draft' ? 'Yeniden hazırla' : 'Taslağı hazırla'}
                    </Button>
                  )}
                </Space>
              ),
            },
          ]}
        />
      </Card>
    </Space>
  );
}
