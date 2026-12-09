import {
  App,
  Alert,
  Button,
  Card,
  Descriptions,
  Popconfirm,
  Select,
  Skeleton,
  Space,
  Table,
  Tabs,
  Tag,
} from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import {
  useActivateHousehold,
  useChangeNotificationChannel,
  useDeactivateHousehold,
  useGetHousehold,
  useResetOtpQuota,
} from '../../api/generated/endpoints/haneler/haneler';
import type { ResponsibleHistoryDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatDateTime } from '../../lib/format';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { StatementView } from '../ledger/StatementView';
import { HouseholdMilkReport } from '../milk/HouseholdMilkReport';
import { ChangeResponsibleModal } from './ChangeResponsibleModal';
import { HouseholdFormModal } from './HouseholdFormModal';
import { channelLabel, statusLabel } from './labels';

export default function HouseholdDetailPage() {
  const { id = '' } = useParams();
  const { hasPermission, me } = useAuth();
  const client = useQueryClient();
  const { message, modal } = App.useApp();
  const { data, isPending, error } = useGetHousehold(id);
  const [editOpen, setEditOpen] = useState(false);
  const [responsibleOpen, setResponsibleOpen] = useState(false);

  const onDone = () => invalidateByPrefix(client, '/api/households');
  const onError = (e: unknown) => void message.error(describeError(e));
  const deactivate = useDeactivateHousehold({
    mutation: {
      onSuccess: async () => {
        void message.success('Hane pasifleştirildi.');
        await onDone();
      },
      onError,
    },
  });
  const activate = useActivateHousehold({
    mutation: {
      onSuccess: async () => {
        void message.success('Hane yeniden aktifleştirildi.');
        await onDone();
      },
      onError,
    },
  });
  const channel = useChangeNotificationChannel({
    mutation: {
      onSuccess: async () => {
        void message.success('Bildirim kanalı güncellendi.');
        await onDone();
      },
      onError,
    },
  });
  const resetQuota = useResetOtpQuota({
    mutation: {
      onSuccess: () => void message.success('Günlük OTP (SMS) kotası sıfırlandı.'),
      onError,
    },
  });

  if (isPending) return <Skeleton active />;
  if (error || !data) {
    return <Alert type="error" showIcon title={describeError(error, 'Hane yüklenemedi.')} />;
  }
  const { household, responsibleHistory } = data.data;
  const canManage = hasPermission(P.HouseholdsManage);
  const canDeactivate = hasPermission(P.HouseholdsDeactivate);
  const canQuota = hasPermission(P.HouseholdsOtpQuotaReset);
  const canChannel =
    hasPermission(P.HouseholdsChangeChannel) ||
    (hasPermission(P.HouseholdsChangeChannelOwn) && me?.householdId === household.id);

  const confirmResetQuota = () =>
    modal.confirm({
      title: 'OTP (SMS) kotası sıfırlansın mı?',
      content: `${household.displayName} hanesinin sorumlusunun günlük SMS kodu kotası sıfırlanacak ve takılı doğrulama kilidi kalkacak. Bu işlem işlem kayıtlarına yazılır.`,
      okText: 'Kotayı sıfırla',
      cancelText: 'Vazgeç',
      onOk: () => resetQuota.mutateAsync({ id: household.id }).catch(() => undefined),
    });

  const canLedger =
    hasPermission(P.LedgerView) ||
    (hasPermission(P.LedgerViewOwn) && me?.householdId === household.id);

  const canMilk =
    hasPermission(P.MilkView) || (hasPermission(P.MilkViewOwn) && me?.householdId === household.id);

  const info = (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Card
        title={`${household.displayName} (Üye no: ${household.memberNo})`}
        extra={
          <Space wrap>
            {canManage && (
              <>
                <Button onClick={() => setEditOpen(true)}>Düzenle</Button>
                <Button onClick={() => setResponsibleOpen(true)}>Sorumluyu değiştir</Button>
              </>
            )}
            {canQuota && <Button onClick={confirmResetQuota}>OTP kotasını sıfırla</Button>}
            {canDeactivate &&
              (household.status === 'Active' ? (
                <Popconfirm
                  title="Hane pasifleştirilsin mi?"
                  okText="Pasifleştir"
                  cancelText="Vazgeç"
                  onConfirm={() => deactivate.mutate({ id: household.id })}
                >
                  <Button danger loading={deactivate.isPending}>
                    Pasifleştir
                  </Button>
                </Popconfirm>
              ) : (
                <Button
                  loading={activate.isPending}
                  onClick={() => activate.mutate({ id: household.id })}
                >
                  Yeniden aktifleştir
                </Button>
              ))}
          </Space>
        }
      >
        <Descriptions column={{ xs: 1, md: 2 }} bordered size="small">
          <Descriptions.Item label="Durum">
            <Tag color={household.status === 'Active' ? 'green' : 'default'}>
              {statusLabel(household.status)}
            </Tag>
          </Descriptions.Item>
          <Descriptions.Item label="Bildirim kanalı">
            {canChannel ? (
              <Select
                style={{ width: 160 }}
                value={household.notificationChannel ?? undefined}
                loading={channel.isPending}
                onChange={(v: 'App' | 'Sms') =>
                  channel.mutate({ id: household.id, data: { channel: v } })
                }
                options={[
                  { value: 'App', label: 'Uygulama' },
                  { value: 'Sms', label: 'SMS' },
                ]}
              />
            ) : (
              channelLabel(household.notificationChannel)
            )}
          </Descriptions.Item>
          <Descriptions.Item label="Sorumlu">
            {household.responsible?.fullName ?? '-'}
          </Descriptions.Item>
          <Descriptions.Item label="TC kimlik no">
            {household.responsible?.maskedNationalId ?? '-'}
          </Descriptions.Item>
          <Descriptions.Item label="Telefon">
            {household.responsible?.phone ?? '-'}
          </Descriptions.Item>
        </Descriptions>
      </Card>
      {responsibleHistory && (
        <Card title="Sorumluluk geçmişi">
          <Table<ResponsibleHistoryDto>
            rowKey={(r) => `${r.personId}-${r.validFrom}`}
            size="small"
            pagination={false}
            dataSource={responsibleHistory}
            columns={[
              { title: 'Ad soyad', dataIndex: 'fullName' },
              { title: 'TC kimlik no', dataIndex: 'maskedNationalId' },
              { title: 'Başlangıç', dataIndex: 'validFrom', render: formatDateTime },
              {
                title: 'Bitiş',
                dataIndex: 'validTo',
                render: (v: string | null) => (v ? formatDate(v) : 'Güncel'),
              },
            ]}
          />
        </Card>
      )}
    </Space>
  );

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Link to="/haneler">← Hane listesi</Link>
      {canLedger || canMilk ? (
        <Tabs
          items={[
            { key: 'info', label: 'Hane bilgileri', children: info },
            ...(canLedger
              ? [
                  {
                    key: 'ledger',
                    label: 'Cari hesap',
                    children: (
                      <Card>
                        <StatementView householdId={household.id} />
                      </Card>
                    ),
                  },
                ]
              : []),
            ...(canMilk
              ? [
                  {
                    key: 'milk',
                    label: 'Süt',
                    children: (
                      <Card>
                        <HouseholdMilkReport householdId={household.id} />
                      </Card>
                    ),
                  },
                ]
              : []),
          ]}
        />
      ) : (
        info
      )}
      <HouseholdFormModal
        open={editOpen}
        onClose={() => setEditOpen(false)}
        household={household}
      />
      <ChangeResponsibleModal
        open={responsibleOpen}
        onClose={() => setResponsibleOpen(false)}
        householdId={household.id}
      />
    </Space>
  );
}
