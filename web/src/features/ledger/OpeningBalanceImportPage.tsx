import { InboxOutlined } from '@ant-design/icons';
import {
  App,
  Alert,
  Button,
  Card,
  Result,
  Space,
  Statistic,
  Table,
  Tag,
  Typography,
  Upload,
} from 'antd';
import type { UploadFile } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import {
  useApplyOpeningBalanceImport,
  usePreviewOpeningBalanceImport,
} from '../../api/generated/endpoints/cari-hesap/cari-hesap';
import type {
  OpeningAction,
  OpeningBalancePreviewDto,
  OpeningBalanceResultDto,
  OpeningRowPreviewDto,
} from '../../api/generated/model';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { toNumber } from '../../lib/format';
import { invalidateByPrefix } from '../../lib/queryHelpers';

const ACTION_LABEL: Record<OpeningAction, { text: string; color: string }> = {
  Add: { text: 'Eklenecek', color: 'green' },
  Skip: { text: 'Atlanacak', color: 'default' },
  Error: { text: 'Hatalı', color: 'red' },
};

const MAX_BYTES = 10 * 1024 * 1024;

export default function OpeningBalanceImportPage() {
  const client = useQueryClient();
  const { message } = App.useApp();
  const preview = usePreviewOpeningBalanceImport();
  const apply = useApplyOpeningBalanceImport();
  const [file, setFile] = useState<File | null>(null);
  const [result, setResult] = useState<OpeningBalancePreviewDto | null>(null);
  const [applied, setApplied] = useState<OpeningBalanceResultDto | null>(null);
  const [error, setError] = useState<string | null>(null);

  const reset = () => {
    setFile(null);
    setResult(null);
    setApplied(null);
    setError(null);
  };

  const runPreview = async (f: File) => {
    setError(null);
    setResult(null);
    setApplied(null);
    try {
      const response = await preview.mutateAsync({ data: { file: f } });
      setResult(response.data);
    } catch (e) {
      setError(describeError(e, 'Dosya okunamadı.'));
    }
  };

  const runApply = async () => {
    if (!file || !result) return;
    setError(null);
    try {
      // Önizlemedeki dosya özeti geri gönderilir: farklı dosya sunucuda 409 ile reddedilir.
      const response = await apply.mutateAsync({
        data: { file, expectedSha256: result.fileSha256 },
      });
      setApplied(response.data);
      setResult(null);
      void message.success('Açılış bakiyeleri içe aktarıldı.');
      await Promise.all([
        invalidateByPrefix(client, '/api/ledger'),
        invalidateByPrefix(client, '/api/settlement'),
      ]);
    } catch (e) {
      setError(describeError(e, 'İçe aktarma başarısız.'));
    }
  };

  if (applied) {
    return (
      <Result
        status="success"
        title="Açılış bakiyeleri aktarıldı"
        subTitle={
          <>
            {toNumber(applied.addedCount)} hane eklendi, {toNumber(applied.skippedCount)} atlandı.
            Toplam borç: <Money value={applied.totalDebit} />, toplam alacak:{' '}
            <Money value={applied.totalCredit} />.
          </>
        }
        extra={[
          <Link key="list" to="/cari-hesap">
            <Button type="primary">Bakiyelere git</Button>
          </Link>,
          <Button key="again" onClick={reset}>
            Yeni dosya yükle
          </Button>,
        ]}
      />
    );
  }

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Card title="Açılış bakiyesi içe aktarma">
        <Alert
          type="warning"
          showIcon
          style={{ marginBottom: 16 }}
          title="Pozitif tutar = hanenin borcu, negatif tutar = hanenin alacağı."
          description="Dosyada 'Üye Kodu' ve 'Önceki Dönem Devir Borcu' sütunları bulunmalıdır. Kayıtlar şimdiki açık döneme yazılır. Aynı hane için ikinci aktarım yapılamaz; düzeltme için önce kayıt ters çevrilir."
        />
        <Typography.Paragraph type="secondary">
          Mevcut alışveriş uygulamasından alınan devir listesini (.xlsx) yükleyin. Önce önizleme
          gösterilir; hatalı satır varsa aktarım yapılamaz (hepsi ya da hiçbiri yazılır).
        </Typography.Paragraph>
        <Upload.Dragger
          accept=".xlsx"
          maxCount={1}
          multiple={false}
          fileList={file ? [{ uid: '1', name: file.name, status: 'done' } as UploadFile] : []}
          beforeUpload={(f) => {
            if (f.size > MAX_BYTES) {
              setError('Dosya çok büyük (en fazla 10 MB).');
              return Upload.LIST_IGNORE;
            }
            setFile(f);
            void runPreview(f);
            return false;
          }}
          onRemove={reset}
        >
          <p className="ant-upload-drag-icon">
            <InboxOutlined />
          </p>
          <p>Excel dosyasını buraya sürükleyin veya seçmek için tıklayın</p>
        </Upload.Dragger>
        {error && <Alert type="error" showIcon title={error} style={{ marginTop: 16 }} />}
      </Card>

      {preview.isPending && <Card loading />}

      {result && (
        <Card
          title="Önizleme"
          extra={
            <Button
              type="primary"
              disabled={!result.canApply}
              loading={apply.isPending}
              onClick={() => void runApply()}
            >
              Uygula
            </Button>
          }
        >
          <Space size="large" wrap style={{ marginBottom: 16 }}>
            <Statistic title="Eklenecek" value={toNumber(result.addCount)} />
            <Statistic title="Atlanacak" value={toNumber(result.skipCount)} />
            <Statistic
              title="Hatalı"
              value={toNumber(result.errorCount)}
              styles={{
                content: { color: toNumber(result.errorCount) > 0 ? '#cf1322' : undefined },
              }}
            />
            <Statistic
              title="Toplam borç"
              value={0}
              valueRender={() => <Money value={result.totalDebit} />}
            />
            <Statistic
              title="Toplam alacak"
              value={0}
              valueRender={() => <Money value={result.totalCredit} />}
            />
          </Space>
          {!result.canApply && (
            <Alert
              type="warning"
              showIcon
              style={{ marginBottom: 16 }}
              title="Hatalı satırlar var ya da aktarılacak kayıt yok; aktarım yapılamaz. Dosyayı düzeltip yeniden yükleyin."
            />
          )}
          <Table<OpeningRowPreviewDto>
            rowKey={(r) => String(r.rowNumber)}
            size="small"
            dataSource={result.rows}
            pagination={{ pageSize: 25, showSizeChanger: false }}
            columns={[
              { title: 'Satır', dataIndex: 'rowNumber', width: 70 },
              { title: 'Üye no', dataIndex: 'memberNo' },
              { title: 'Hane', dataIndex: 'householdName', render: (v: string | null) => v ?? '-' },
              {
                title: 'İşlem',
                dataIndex: 'action',
                render: (a: OpeningAction) => (
                  <Tag color={ACTION_LABEL[a].color}>{ACTION_LABEL[a].text}</Tag>
                ),
              },
              {
                title: 'Yön',
                dataIndex: 'direction',
                render: (d: OpeningRowPreviewDto['direction']) =>
                  d === 'Debit' ? (
                    <Tag color="red">Borç</Tag>
                  ) : d === 'Credit' ? (
                    <Tag color="green">Alacak</Tag>
                  ) : (
                    ''
                  ),
              },
              {
                title: 'Tutar',
                align: 'right',
                render: (_, r) => (r.direction ? <Money value={r.amount} /> : ''),
              },
              {
                title: 'Hata / uyarı',
                render: (_, r) => (
                  <>
                    {r.errors.map((m) => (
                      <div key={`e-${m}`}>
                        <Typography.Text type="danger">{m}</Typography.Text>
                      </div>
                    ))}
                    {r.warnings.map((m) => (
                      <div key={`w-${m}`}>
                        <Typography.Text type="warning">{m}</Typography.Text>
                      </div>
                    ))}
                  </>
                ),
              },
            ]}
          />
        </Card>
      )}
    </Space>
  );
}
