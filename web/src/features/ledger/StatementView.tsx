import { RollbackOutlined } from '@ant-design/icons';
import { Alert, Button, Card, Col, Empty, Row, Select, Space, Statistic, Table, Tag } from 'antd';
import { useState } from 'react';
import { ApiError } from '../../api/errors';
import {
  useGetHouseholdBalance,
  useGetHouseholdStatement,
} from '../../api/generated/endpoints/cari-hesap/cari-hesap';
import type { BalanceSummaryDto, LedgerEntryDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { BalanceTag, CREDIT_COLOR, Money, SignedMoney } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatQuantity, formatUnitPrice, toNumber } from '../../lib/format';
import { periodLabel } from '../../lib/period';
import { SOURCE_FILTER_OPTIONS, paymentMethodLabel, sourceTagLabel, unitLabel } from './labels';
import { ReverseEntryModal } from './ReverseEntryModal';

const PAGE_SIZE = 20;

export function SummaryCards({ summary }: { summary: BalanceSummaryDto }) {
  const closing = toNumber(summary.closingBalance);
  return (
    <Row gutter={[16, 16]}>
      <Col xs={12} md={8} xl={4}>
        <Statistic
          title="Devir / açılış"
          valueRender={() => <SignedMoney value={summary.carryIn} />}
          value={0}
        />
      </Col>
      <Col xs={12} md={8} xl={4}>
        <Statistic
          title="Süt alacağı"
          valueRender={() => (
            <span style={{ color: CREDIT_COLOR }}>
              + <Money value={summary.milkEarnings} />
            </span>
          )}
          value={0}
        />
      </Col>
      <Col xs={12} md={8} xl={4}>
        <Statistic
          title="Kesintiler"
          valueRender={() => <SignedMoney value={-toNumber(summary.deductions)} />}
          value={0}
        />
      </Col>
      <Col xs={12} md={8} xl={4}>
        <Statistic
          title="Ödemeler"
          valueRender={() => <SignedMoney value={-toNumber(summary.payouts)} />}
          value={0}
        />
      </Col>
      <Col xs={24} md={16} xl={8}>
        <Statistic
          title={
            <Space>
              Bakiye <BalanceTag value={summary.closingBalance} />
            </Space>
          }
          valueRender={() => (
            <>
              <SignedMoney value={summary.closingBalance} strong />
              <div style={{ fontSize: 12, color: '#8c8c8c' }}>
                {closing > 0
                  ? 'Kooperatif haneye borçlu'
                  : closing < 0
                    ? 'Hane kooperatife borçlu'
                    : ''}
              </div>
            </>
          )}
          value={0}
        />
      </Col>
    </Row>
  );
}

/** Bir hanenin cari hesap dökümü: dönem seçici, dönem özeti, sayfalı kayıtlar, ters kayıt. */
export function StatementView({ householdId }: { householdId: string }) {
  const { hasPermission } = useAuth();
  const canReverse = hasPermission(P.LedgerEntryReverse);
  const [periodId, setPeriodId] = useState<string | undefined>(undefined);
  const [source, setSource] = useState<string | undefined>(undefined);
  const [page, setPage] = useState(1);
  const [reversing, setReversing] = useState<LedgerEntryDto | null>(null);
  const [hovered, setHovered] = useState<string | null>(null);

  const overview = useGetHouseholdBalance(householdId);
  const statement = useGetHouseholdStatement(householdId, {
    page,
    pageSize: PAGE_SIZE,
    ...(periodId ? { periodId } : {}),
    ...(source ? { source } : {}),
  });

  const periodOptions = overview.data
    ? [
        ...(overview.data.data.currentPeriod
          ? [
              {
                value: overview.data.data.currentPeriod.id,
                label: `${periodLabel(overview.data.data.currentPeriod)} (şimdiki)`,
              },
            ]
          : []),
        ...overview.data.data.previous.map((p) => ({
          value: p.period.id,
          label: `${periodLabel(p.period)}${p.period.status === 'Closed' ? ' (kapalı)' : ''}`,
        })),
      ]
    : [];

  const entries = statement.data?.data.entries.items ?? [];
  // Ters kayıtların kaynağı "Ledger"dır; etiket için orijinal kaydın kaynağı (aynı sayfadaysa) kullanılır.
  const byId = new Map(entries.map((x) => [x.id, x]));
  const sourceOf = (e: LedgerEntryDto): string =>
    e.reversesEntryId
      ? (byId.get(e.reversesEntryId)?.sourceModule ?? e.sourceModule)
      : e.sourceModule;
  // Ters çevrilen kayıt ile onun ters kaydı birlikte vurgulanır.
  const linked = new Set<string>();
  if (hovered) {
    const hoveredEntry = entries.find((e) => e.id === hovered);
    linked.add(hovered);
    if (hoveredEntry?.reversesEntryId) linked.add(hoveredEntry.reversesEntryId);
    const reversal = entries.find((e) => e.reversesEntryId === hovered);
    if (reversal) linked.add(reversal.id);
  }

  const denied =
    [statement.error, overview.error].find(
      (e) => e instanceof ApiError && (e.status === 404 || e.status === 403),
    ) !== undefined;
  if (denied) {
    return (
      <Alert
        type="warning"
        showIcon
        title="Hane bulunamadı ya da erişim yetkiniz yok"
        description="Bu hanenin cari hesabını görüntüleme yetkiniz yok ya da hane mevcut değil."
      />
    );
  }

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Space wrap>
        <span>Dönem:</span>
        <Select
          style={{ minWidth: 280 }}
          placeholder="Şimdiki dönem"
          allowClear
          value={periodId}
          loading={overview.isPending}
          options={periodOptions}
          onChange={(v: string | undefined) => {
            setPeriodId(v);
            setPage(1);
          }}
          aria-label="Dönem"
        />
        <span>Kaynak:</span>
        <Select
          style={{ minWidth: 200 }}
          placeholder="Tüm kayıtlar"
          allowClear
          value={source}
          options={SOURCE_FILTER_OPTIONS}
          onChange={(v: string | undefined) => {
            setSource(v);
            setPage(1);
          }}
          aria-label="Kaynak"
        />
        {statement.data?.data.period && (
          <Tag>
            {periodLabel(statement.data.data.period)}
            {statement.data.data.period.status === 'Closed' ? ' · kapalı' : ' · açık'}
          </Tag>
        )}
      </Space>
      {statement.error && <Alert type="error" showIcon title={describeError(statement.error)} />}
      <Card title="Dönem özeti" size="small" loading={statement.isPending}>
        {statement.data &&
          (statement.data.data.period ? (
            <SummaryCards summary={statement.data.data.summary} />
          ) : (
            <Empty description="Henüz dönem oluşmamış; bu hanede kayıt yok." />
          ))}
      </Card>
      <Table<LedgerEntryDto>
        rowKey="id"
        size="small"
        loading={statement.isPending}
        dataSource={entries}
        locale={{ emptyText: 'Bu dönemde kayıt yok' }}
        rowClassName={(e) =>
          [linked.has(e.id) ? 'ledger-row-linked' : '', e.isReversed ? 'ledger-row-reversed' : '']
            .filter(Boolean)
            .join(' ')
        }
        onRow={(e) => ({
          onMouseEnter: () => setHovered(e.id),
          onMouseLeave: () => setHovered(null),
        })}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: toNumber(statement.data?.data.entries.totalCount),
          showSizeChanger: false,
          onChange: setPage,
        }}
        columns={[
          { title: 'Tarih', dataIndex: 'occurredAt', render: formatDate, width: 100 },
          {
            title: 'Kayıt',
            render: (_, e) => (
              <Space orientation="vertical" size={0}>
                <span>
                  {e.categoryLabel}
                  {e.paymentMethod ? ` (${paymentMethodLabel(e.paymentMethod)})` : ''}
                </span>
                {e.description && <span style={{ color: '#8c8c8c' }}>{e.description}</span>}
                <Space size={4} wrap>
                  {sourceTagLabel(sourceOf(e)) && (
                    <Tag color="blue">{sourceTagLabel(sourceOf(e))}</Tag>
                  )}
                  {e.reversesEntryId && (
                    <Tag color="orange">
                      Düzeltme kaydı · düzeltilen kayıt: {formatDate(e.reversesEntryOccurredAt)}
                    </Tag>
                  )}
                  {e.isReversed && <Tag color="default">Ters çevrildi</Tag>}
                </Space>
              </Space>
            ),
          },
          {
            title: 'Miktar',
            align: 'right',
            render: (_, e) =>
              e.quantity !== null && e.unit
                ? `${formatQuantity(e.quantity)} ${unitLabel(e.unit)} × ${formatUnitPrice(e.unitPrice)}`
                : '',
          },
          { title: 'İşlemi yapan', dataIndex: 'actorName', render: (v: string | null) => v ?? '-' },
          {
            title: 'Borç / alacak',
            align: 'right',
            render: (_, e) => (
              <Space size={4}>
                <Tag color={e.direction === 'Credit' ? 'green' : 'red'}>
                  {e.direction === 'Credit' ? 'Alacak' : 'Borç'}
                </Tag>
                <SignedMoney value={e.signedAmount} className="ledger-amount" />
              </Space>
            ),
          },
          ...(canReverse
            ? [
                {
                  title: '',
                  width: 160,
                  render: (_: unknown, e: LedgerEntryDto) =>
                    e.canReverse ? (
                      <Button
                        size="small"
                        icon={<RollbackOutlined />}
                        onClick={() => setReversing(e)}
                      >
                        Ters çevir
                      </Button>
                    ) : e.sourceModule === 'Advance' && !e.isReversed && !e.reversesEntryId ? (
                      // Avans kayıtları genel ters kayıtla düzeltilmez (409); ayrı işlem kullanılır.
                      <span style={{ color: '#8c8c8c' }}>Avans ekranından geri alınır</span>
                    ) : (e.sourceModule === 'Water' || e.sourceModule === 'Machine') &&
                      !e.isReversed &&
                      !e.reversesEntryId ? (
                      // Su/makine kayıtları genel ters kayıtla düzeltilmez; kullanım düzeltmesiyle düzeltilir.
                      <span style={{ color: '#8c8c8c' }}>Rezervasyon ekranından düzeltilir</span>
                    ) : null,
                },
              ]
            : []),
        ]}
      />
      <ReverseEntryModal entry={reversing} onClose={() => setReversing(null)} />
    </Space>
  );
}
