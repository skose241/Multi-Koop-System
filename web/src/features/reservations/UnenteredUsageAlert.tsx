import { Alert, Collapse, Table } from 'antd';
import { Link } from 'react-router-dom';
import type { UnenteredReservationDto, UnenteredUsageWarningDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { toNumber } from '../../lib/format';
import { KIND_LABEL } from './labels';
import { formatRange } from './time';

/**
 * Hakediş taslağı uyarısı: dönemde bitmiş ama kullanım saati girilmemiş onaylı su/makine işleri.
 * Onayı engellemez; saat sonra girilirse borç açık döneme yazılır.
 */
export function UnenteredUsageAlert({
  warning,
}: {
  warning: UnenteredUsageWarningDto | undefined;
}) {
  const { hasAnyPermission } = useAuth();
  const count = toNumber(warning?.count);
  if (!warning || count === 0) return null;
  const canOpen = hasAnyPermission([P.WaterApprove, P.MachineApprove]);
  const items = warning.items ?? [];
  return (
    <Alert
      type="warning"
      showIcon
      style={{ marginBottom: 16 }}
      title={`Kullanım saati girilmemiş ${count} su/makine işi var`}
      description={
        <>
          <div>
            Bu işlerin borcu henüz cari hesaba yazılmadı. Bu uyarı hakedişi onaylamayı engellemez;
            saatler dönem kapandıktan sonra girilirse borç açık döneme &quot;geç girilen
            kullanım&quot; olarak yazılır (gerçek tarih ve o günün saat ücreti korunur).
            {canOpen && (
              <>
                {' '}
                <Link to="/rezervasyonlar/kullanim">Kullanım saatlerine git</Link>
              </>
            )}
          </div>
          <Collapse
            ghost
            items={[
              {
                key: 'list',
                label:
                  items.length < count
                    ? `Liste (${items.length} / ${count} iş gösteriliyor)`
                    : `Liste (${count} iş)`,
                children: (
                  <Table<UnenteredReservationDto>
                    rowKey="reservationId"
                    size="small"
                    pagination={false}
                    dataSource={items}
                    columns={[
                      { title: 'Tür', render: (_, r) => KIND_LABEL[r.kind] },
                      { title: 'Kaynak', dataIndex: 'resourceName' },
                      { title: 'Hane', render: (_, r) => `${r.memberNo} · ${r.householdName}` },
                      { title: 'Saat', render: (_, r) => formatRange(r.startAt, r.endAt) },
                      {
                        title: '',
                        render: (_, r) =>
                          canOpen ? (
                            <Link to={`/rezervasyonlar/${r.reservationId}`}>Ayrıntı</Link>
                          ) : null,
                      },
                    ]}
                  />
                ),
              },
            ]}
          />
        </>
      }
    />
  );
}
