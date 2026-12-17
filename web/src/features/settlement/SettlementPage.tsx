import {
  Alert,
  App,
  Button,
  Card,
  Col,
  Descriptions,
  Input,
  Row,
  Space,
  Statistic,
  Table,
  Tag,
} from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useRef, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { ApiError } from '../../api/errors';
import {
  useApproveSettlement,
  useGetSettlement,
  usePrepareSettlement,
} from '../../api/generated/endpoints/hakedis/hakedis';
import type { SettlementLineDto, SettlementRunDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { BalanceTag, Money, SignedMoney } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDateTime, toNumber } from '../../lib/format';
import { periodLabel } from '../../lib/period';
import { isBeforeTurkeyToday } from '../../lib/turkeyTime';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { UnenteredUsageAlert } from '../reservations/UnenteredUsageAlert';

const PAGE_SIZE = 50;

export default function SettlementPage() {
  const { periodId = '' } = useParams();
  const { hasPermission } = useAuth();
  const canPrepare = hasPermission(P.SettlementPrepare);
  const canApprove = hasPermission(P.SettlementApprove);
  const client = useQueryClient();
  const { message, modal } = App.useApp();
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [actionError, setActionError] = useState<string | null>(null);

  const { data, isPending, error } = useGetSettlement(periodId, {
    page,
    pageSize: PAGE_SIZE,
    ...(search ? { search } : {}),
  });
  const refresh = () =>
    Promise.all([
      invalidateByPrefix(client, '/api/settlement'),
      invalidateByPrefix(client, '/api/ledger'),
    ]);

  const prepare = usePrepareSettlement({
    mutation: {
      onSuccess: async () => {
        setActionError(null);
        void message.success('Hakediş taslağı hazırlandı.');
        await refresh();
      },
      onError: (e) => setActionError(describeError(e)),
    },
  });
  const approve = useApproveSettlement();
  // Onayda çift tıklama: istek sürerken ikinci onay gönderilmez.
  const approving = useRef(false);

  const notPrepared = error instanceof ApiError && error.status === 404 && !!periodId;
  const run: SettlementRunDto | undefined = data?.data.run;

  const confirmApprove = (r: SettlementRunDto) =>
    modal.confirm({
      title: 'Hakediş onaylansın ve dönem kilitlensin mi?',
      width: 520,
      okText: 'Onayla ve kilitle',
      okButtonProps: { danger: true },
      cancelText: 'Vazgeç',
      content: (
        <>
          <p>
            <strong>{periodLabel(r.period)}</strong> dönemi, gördüğünüz{' '}
            <strong>revizyon {String(r.revision)}</strong> taslağıyla onaylanacak.
          </p>
          <p>
            Bu işlem <strong>geri alınamaz</strong>: dönem kilitlenir, kapanmış döneme kayıt
            eklenemez. Sıfır olmayan kapanış bakiyeleri (artı ve eksi) sonraki dönemin ilk kaydı
            olarak devredilir. Taslak hazırlandıktan sonra defterde değişiklik olduysa onay
            reddedilir.
          </p>
        </>
      ),
      onOk: async () => {
        if (approving.current) return;
        approving.current = true;
        try {
          await approve.mutateAsync({ periodId, data: { revision: r.revision } });
          setActionError(null);
          void message.success('Hakediş onaylandı; dönem kilitlendi.');
        } catch (e) {
          setActionError(describeError(e));
        }
        approving.current = false;
        // Başarıda da başarısızlıkta da (stale/kapalı) güncel durum yüklenir.
        await refresh();
      },
    });

  const header = <Link to="/donemler">← Dönemler</Link>;

  if (isPending) return <Card loading />;

  if (notPrepared) {
    return (
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        {header}
        <Card title="Hakediş">
          <Alert type="info" showIcon title="Bu dönem için hakediş taslağı henüz hazırlanmadı." />
          {actionError && (
            <Alert type="error" showIcon title={actionError} style={{ marginTop: 16 }} />
          )}
          {canPrepare && (
            <Button
              type="primary"
              style={{ marginTop: 16 }}
              loading={prepare.isPending}
              onClick={() => prepare.mutate({ periodId })}
            >
              Taslağı hazırla
            </Button>
          )}
        </Card>
      </Space>
    );
  }
  if (error || !data || !run) {
    return <Alert type="error" showIcon title={describeError(error, 'Hakediş yüklenemedi.')} />;
  }

  const isDraft = run.status === 'Draft';
  const periodEnded = isBeforeTurkeyToday(run.period.endDate);
  const t = run.totals;

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      {header}
      <Card
        title={`Hakediş: ${periodLabel(run.period)}`}
        extra={
          <Space wrap>
            {isDraft && canPrepare && (
              <Button loading={prepare.isPending} onClick={() => prepare.mutate({ periodId })}>
                Yeniden hazırla
              </Button>
            )}
            {isDraft && canApprove && (
              <Button
                type="primary"
                danger
                disabled={run.isStale || !periodEnded}
                loading={approve.isPending}
                onClick={() => confirmApprove(run)}
              >
                Onayla ve kilitle
              </Button>
            )}
          </Space>
        }
      >
        {run.isStale && (
          <Alert
            type="error"
            showIcon
            style={{ marginBottom: 16 }}
            title="Taslak güncel değil"
            description="Taslak hazırlandıktan sonra deftere kayıt girildi. Bu taslak onaylanamaz; taslağı yeniden hazırlayın."
            action={
              canPrepare && (
                <Button size="small" danger onClick={() => prepare.mutate({ periodId })}>
                  Yeniden hazırla
                </Button>
              )
            }
          />
        )}
        {isDraft && <UnenteredUsageAlert warning={run.unenteredUsage} />}
        {isDraft && !periodEnded && (
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            title="Dönem henüz bitmedi; dönem sonu geçmeden onaylanıp kapatılamaz."
          />
        )}
        {!isDraft && (
          <Alert
            type="success"
            showIcon
            style={{ marginBottom: 16 }}
            title="Hakediş onaylandı ve dönem kilitlendi."
          />
        )}
        {actionError && (
          <Alert
            type="error"
            showIcon
            closable
            onClose={() => setActionError(null)}
            style={{ marginBottom: 16 }}
            title={actionError}
          />
        )}
        <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
          <Descriptions.Item label="Durum">
            {isDraft ? <Tag color="blue">Taslak</Tag> : <Tag color="green">Onaylandı</Tag>}
          </Descriptions.Item>
          <Descriptions.Item label="Revizyon">{String(run.revision)}</Descriptions.Item>
          <Descriptions.Item label="Hazırlayan">
            {run.preparedByName ?? '-'} ({formatDateTime(run.preparedAt)})
          </Descriptions.Item>
          <Descriptions.Item label="Onaylayan">
            {run.approvedAt
              ? `${run.approvedByName ?? '-'} (${formatDateTime(run.approvedAt)})`
              : '-'}
          </Descriptions.Item>
        </Descriptions>
        <Row gutter={[16, 16]} style={{ marginTop: 16 }}>
          <Col xs={12} md={6} xl={3}>
            <Statistic title="Hane sayısı" value={toNumber(t.householdCount)} />
          </Col>
          <Col xs={12} md={6} xl={3}>
            <Statistic
              title="Devir / açılış"
              value={0}
              valueRender={() => <SignedMoney value={t.carryIn} />}
            />
          </Col>
          <Col xs={12} md={6} xl={3}>
            <Statistic
              title="Süt alacağı"
              value={0}
              valueRender={() => <Money value={t.milkEarnings} />}
            />
          </Col>
          <Col xs={12} md={6} xl={3}>
            <Statistic
              title="Kesintiler"
              value={0}
              valueRender={() => <Money value={t.deductions} />}
            />
          </Col>
          <Col xs={12} md={6} xl={3}>
            <Statistic title="Ödemeler" value={0} valueRender={() => <Money value={t.payouts} />} />
          </Col>
          <Col xs={12} md={6} xl={3}>
            <Statistic
              title="Toplam bakiye"
              value={0}
              valueRender={() => <SignedMoney value={t.closingBalance} strong />}
            />
          </Col>
          <Col xs={12} md={6} xl={3}>
            <Statistic
              title="Ödenecek (alacaklı haneler)"
              value={0}
              valueRender={() => <Money value={t.totalPayable} />}
            />
          </Col>
          <Col xs={12} md={6} xl={3}>
            <Statistic
              title="Tahsil edilecek (borçlu haneler)"
              value={0}
              valueRender={() => <Money value={t.totalReceivable} />}
            />
          </Col>
        </Row>
      </Card>
      <Card title="Hane satırları">
        <Input.Search
          allowClear
          placeholder="Üye no veya ad ile ara"
          style={{ width: 300, marginBottom: 16 }}
          onSearch={(v) => {
            setSearch(v.trim());
            setPage(1);
          }}
        />
        <Table<SettlementLineDto>
          rowKey="householdId"
          size="small"
          dataSource={data.data.lines.items}
          locale={{ emptyText: 'Kayıt bulunamadı' }}
          pagination={{
            current: page,
            pageSize: PAGE_SIZE,
            total: toNumber(data.data.lines.totalCount),
            showSizeChanger: false,
            onChange: setPage,
          }}
          columns={[
            { title: 'Üye no', dataIndex: 'memberNo', width: 100 },
            { title: 'Hane', dataIndex: 'displayName' },
            {
              title: 'Devir / açılış',
              align: 'right',
              render: (_, l) => <SignedMoney value={l.carryIn} />,
            },
            {
              title: 'Süt alacağı',
              align: 'right',
              render: (_, l) => <Money value={l.milkEarnings} />,
            },
            {
              title: 'Kesintiler',
              align: 'right',
              render: (_, l) => <Money value={l.deductions} />,
            },
            { title: 'Ödemeler', align: 'right', render: (_, l) => <Money value={l.payouts} /> },
            {
              title: 'Kapanış',
              align: 'right',
              render: (_, l) => (
                <Space size={4}>
                  <BalanceTag value={l.closingBalance} />
                  <SignedMoney value={l.closingBalance} strong />
                </Space>
              ),
            },
          ]}
        />
      </Card>
    </Space>
  );
}
