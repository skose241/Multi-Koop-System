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
  useApplyMemberImport,
  usePreviewMemberImport,
} from '../../../api/generated/endpoints/haneler/haneler';
import type {
  ImportAction,
  ImportRowPreviewDto,
  MemberImportPreviewDto,
  MemberImportResultDto,
} from '../../../api/generated/model';
import { describeError } from '../../../lib/errorMessages';
import { toNumber } from '../../../lib/format';
import { invalidateByPrefix } from '../../../lib/queryHelpers';

const ACTION_LABEL: Record<ImportAction, { text: string; color: string }> = {
  Add: { text: 'Eklenecek', color: 'green' },
  Update: { text: 'Güncellenecek', color: 'blue' },
  Unchanged: { text: 'Değişiklik yok', color: 'default' },
  Error: { text: 'Hatalı', color: 'red' },
};

const MAX_BYTES = 10 * 1024 * 1024;

export default function MemberImportPage() {
  const client = useQueryClient();
  const { message } = App.useApp();
  const preview = usePreviewMemberImport();
  const apply = useApplyMemberImport();
  const [file, setFile] = useState<File | null>(null);
  const [result, setResult] = useState<MemberImportPreviewDto | null>(null);
  const [applied, setApplied] = useState<MemberImportResultDto | null>(null);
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
      void message.success('Üyeler içe aktarıldı.');
      await invalidateByPrefix(client, '/api/households');
    } catch (e) {
      setError(describeError(e, 'İçe aktarma başarısız.'));
    }
  };

  if (applied) {
    return (
      <Result
        status="success"
        title="İçe aktarma tamamlandı"
        subTitle={`${toNumber(applied.addedCount)} hane eklendi, ${toNumber(applied.updatedCount)} güncellendi, ${toNumber(applied.unchangedCount)} değişmedi.`}
        extra={[
          <Link key="list" to="/haneler">
            <Button type="primary">Hane listesine git</Button>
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
      <Card title="Excel'den üye içe aktarma">
        <Typography.Paragraph type="secondary">
          Mevcut alışveriş uygulamasından alınan üye listesini (.xlsx) yükleyin. Önce önizleme
          gösterilir; hatalı satır varsa aktarım yapılamaz. Eşleştirme üye numarası üzerinden
          yapılır.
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
        {error && <Alert type="error" showIcon message={error} style={{ marginTop: 16 }} />}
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
          <Space size="large" style={{ marginBottom: 16 }}>
            <Statistic title="Eklenecek" value={toNumber(result.addCount)} />
            <Statistic title="Güncellenecek" value={toNumber(result.updateCount)} />
            <Statistic title="Değişiklik yok" value={toNumber(result.unchangedCount)} />
            <Statistic
              title="Hatalı"
              value={toNumber(result.errorCount)}
              styles={{
                content: { color: toNumber(result.errorCount) > 0 ? '#cf1322' : undefined },
              }}
            />
          </Space>
          {!result.canApply && (
            <Alert
              type="warning"
              showIcon
              style={{ marginBottom: 16 }}
              message="Hatalı satırlar var; aktarım yapılamaz. Dosyayı düzeltip yeniden yükleyin."
            />
          )}
          <Table<ImportRowPreviewDto>
            rowKey={(r) => String(r.rowNumber)}
            size="small"
            dataSource={result.rows}
            pagination={{ pageSize: 25, showSizeChanger: false }}
            columns={[
              { title: 'Satır', dataIndex: 'rowNumber', width: 70 },
              { title: 'Üye no', dataIndex: 'memberNo' },
              { title: 'Ad soyad', dataIndex: 'fullName' },
              { title: 'TC kimlik no', dataIndex: 'maskedNationalId' },
              {
                title: 'İşlem',
                dataIndex: 'action',
                render: (a: ImportAction) => (
                  <Tag color={ACTION_LABEL[a].color}>{ACTION_LABEL[a].text}</Tag>
                ),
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
