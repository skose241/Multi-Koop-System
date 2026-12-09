import { DownloadOutlined } from '@ant-design/icons';
import { Alert, App, Button, Card, Input, Select, Space, Statistic, Table, Tag } from 'antd';
import { useState } from 'react';
import { apiDownload } from '../../api/client';
import { useListPeriods } from '../../api/generated/endpoints/hakedis/hakedis';
import {
  getExportMilkReconciliationUrl,
  useGetMilkReconciliation,
} from '../../api/generated/endpoints/süt-takip/süt-takip';
import type { ReconciliationRowDto } from '../../api/generated/model';
import { Money, SignedMoney } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { saveBlob } from '../../lib/download';
import { formatQuantity, toNumber } from '../../lib/format';
import { periodLabel } from '../../lib/period';
import { useDebounced } from '../../lib/useDebounced';

const PAGE_SIZE = 25;

/** Dönem bazında hane başına süt kg (kayıt ve cari ayrı), süt alacağı, kesintiler, hakediş; Excel dışa aktarma. */
export default function ReconciliationPage() {
  const { message } = App.useApp();
  const periods = useListPeriods();
  const [periodId, setPeriodId] = useState<string | undefined>(undefined);
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [downloading, setDownloading] = useState(false);
  const [downloadError, setDownloadError] = useState<string | null>(null);
  const debouncedSearch = useDebounced(search.trim());

  const periodItems = periods.data?.data ?? [];
  // Seçim yoksa şimdiki dönem (yoksa ilk dönem) varsayılır.
  const effectivePeriodId =
    periodId ?? (periodItems.find((p) => p.isCurrent) ?? periodItems[0])?.period.id;

  const report = useGetMilkReconciliation(
    {
      periodId: effectivePeriodId ?? '',
      page,
      pageSize: PAGE_SIZE,
      ...(debouncedSearch ? { search: debouncedSearch } : {}),
    },
    { query: { enabled: effectivePeriodId !== undefined } },
  );
  const totals = report.data?.data.totals;

  const download = async () => {
    if (!effectivePeriodId || downloading) return;
    setDownloading(true);
    setDownloadError(null);
    try {
      // Orval apiFetch yanıtı JSON gibi okuduğu için dosya ham fetch ile (aynı oturum/refresh mantığıyla) indirilir.
      const file = await apiDownload(
        getExportMilkReconciliationUrl(),
        {
          method: 'POST',
          headers: {
            'Content-Type': 'application/json',
            Accept:
              'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet, application/json',
          },
          body: JSON.stringify({ periodId: effectivePeriodId }),
        },
        '.xlsx',
      );
      saveBlob(file.blob, file.filename ?? 'sut-mutabakat.xlsx');
      void message.success('Excel dosyası indirildi.');
    } catch (e) {
      setDownloadError(describeError(e, 'Excel dosyası indirilemedi.'));
    } finally {
      setDownloading(false);
    }
  };

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Card
        title="Süt mutabakat raporu"
        extra={
          <Button
            icon={<DownloadOutlined />}
            loading={downloading}
            disabled={!effectivePeriodId || downloading}
            onClick={() => void download()}
          >
            Excel indir
          </Button>
        }
      >
        <Space wrap size="middle">
          <Select
            style={{ minWidth: 280 }}
            placeholder="Dönem seçin"
            loading={periods.isPending}
            value={effectivePeriodId}
            options={periodItems.map((p) => ({
              value: p.period.id,
              label: `${periodLabel(p.period)}${p.isCurrent ? ' (şimdiki)' : ''}${p.period.status === 'Closed' ? ' (kapalı)' : ''}`,
            }))}
            onChange={(v: string) => {
              setPeriodId(v);
              setPage(1);
            }}
            aria-label="Dönem"
          />
          <Input.Search
            allowClear
            placeholder="Üye no ya da hane adı"
            style={{ width: 240 }}
            value={search}
            onChange={(e) => {
              setSearch(e.target.value);
              setPage(1);
            }}
            aria-label="Ara"
          />
          {report.data?.data.period && (
            <Tag>
              {report.data.data.period.status === 'Closed'
                ? 'Kapalı dönem'
                : 'Açık dönem (güncel hesap)'}
            </Tag>
          )}
        </Space>
        {downloadError && (
          <Alert
            type="error"
            showIcon
            title={downloadError}
            style={{ marginTop: 16 }}
            closable={{ onClose: () => setDownloadError(null) }}
          />
        )}
      </Card>

      {(periods.error || report.error) && (
        <Alert type="error" showIcon title={describeError(periods.error ?? report.error)} />
      )}

      <Card size="small" loading={report.isPending && effectivePeriodId !== undefined}>
        {totals && (
          <Space size="large" wrap>
            <Statistic title="Hane" value={formatQuantity(totals.householdCount)} />
            <Statistic title="Süt kaydı (kg)" value={formatQuantity(totals.totalKg)} />
            <Statistic title="Cari kg" value={formatQuantity(totals.ledgerKg)} />
            <Statistic
              title="Süt alacağı"
              valueRender={() => <Money value={totals.milkEarnings} />}
              value={0}
            />
            <Statistic
              title="Kesintiler"
              valueRender={() => <Money value={totals.deductions} />}
              value={0}
            />
            <Statistic
              title="Ödemeler"
              valueRender={() => <Money value={totals.payouts} />}
              value={0}
            />
            <Statistic
              title="Hakediş"
              valueRender={() => <SignedMoney value={totals.closingBalance} strong />}
              value={0}
            />
          </Space>
        )}
      </Card>

      <Table<ReconciliationRowDto>
        rowKey="householdId"
        size="small"
        loading={report.isPending && effectivePeriodId !== undefined}
        dataSource={report.data?.data.rows.items ?? []}
        scroll={{ x: 'max-content' }}
        locale={{ emptyText: 'Bu dönemde kayıt yok' }}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: toNumber(report.data?.data.rows.totalCount),
          showSizeChanger: false,
          onChange: setPage,
        }}
        columns={[
          { title: 'Üye no', dataIndex: 'memberNo' },
          { title: 'Hane', dataIndex: 'displayName' },
          {
            title: 'Kayıt',
            align: 'right',
            dataIndex: 'recordCount',
            render: (v: number | string) => formatQuantity(v),
          },
          {
            title: 'Süt kaydı (kg)',
            align: 'right',
            dataIndex: 'totalKg',
            render: (v: number | string) => formatQuantity(v),
          },
          {
            title: 'Cari (kg)',
            align: 'right',
            dataIndex: 'ledgerKg',
            render: (v: number | string) => formatQuantity(v),
          },
          {
            title: 'Fark',
            render: (_, r) =>
              r.hasDifference ? <Tag color="red">Fark var</Tag> : <Tag color="green">Tutarlı</Tag>,
          },
          { title: 'Devir', align: 'right', render: (_, r) => <SignedMoney value={r.carryIn} /> },
          {
            title: 'Süt alacağı',
            align: 'right',
            render: (_, r) => <Money value={r.milkEarnings} />,
          },
          { title: 'Kesintiler', align: 'right', render: (_, r) => <Money value={r.deductions} /> },
          { title: 'Ödemeler', align: 'right', render: (_, r) => <Money value={r.payouts} /> },
          {
            title: 'Hakediş',
            align: 'right',
            render: (_, r) => <SignedMoney value={r.closingBalance} strong />,
          },
        ]}
      />
    </Space>
  );
}
