import { Alert, Button, Card, Descriptions, Skeleton, Space, Table, Tag } from 'antd';
import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useGetMilkRecord } from '../../api/generated/endpoints/süt-takip/süt-takip';
import type { MilkCorrectionDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { formatDate, formatDateTime, formatQuantity, formatUnitPrice } from '../../lib/format';
import { ApiError } from '../../api/errors';
import { CorrectMilkModal } from './CorrectMilkModal';
import { sessionLabel, sourceLabel } from './labels';

/** Süt kaydı ayrıntısı: okunan/düzeltilmiş değer, kaynak, giren kişi ve düzeltme geçmişi. */
export default function RecordDetailPage() {
  const { id = '' } = useParams();
  const { me } = useAuth();
  const { data, isPending, error } = useGetMilkRecord(id);
  const [correcting, setCorrecting] = useState(false);

  if (isPending) return <Skeleton active />;
  if (error || !data) {
    if (error instanceof ApiError && (error.status === 404 || error.status === 403)) {
      return (
        <Alert
          type="warning"
          showIcon
          title="Kayıt bulunamadı ya da erişim yetkiniz yok"
          description="Bu süt kaydını görüntüleme yetkiniz yok ya da kayıt mevcut değil."
        />
      );
    }
    return <Alert type="error" showIcon title={describeError(error, 'Kayıt yüklenemedi.')} />;
  }

  const { record, corrections, unitPrice, amount, canCorrect, isPeriodClosed } = data.data;
  const corrected = record.correctedKg !== null;
  // Gerekçe çiftçiye gönderilmez (null); hiçbir satırda yoksa sütunu hiç göstermeyiz.
  const showReason = corrections.some((c) => c.reason !== null);
  const backLink =
    me?.householdId === record.householdId ? (
      <Link to="/sutum">← Sütüm</Link>
    ) : (
      <Link to="/sut/gunluk">← Günlük liste</Link>
    );

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      {backLink}
      <Card
        title={`${record.householdName} (Üye no: ${record.memberNo})`}
        extra={
          canCorrect && (
            <Button type="primary" onClick={() => setCorrecting(true)}>
              Düzelt
            </Button>
          )
        }
      >
        <Descriptions column={{ xs: 1, md: 2 }} bordered size="small">
          <Descriptions.Item label="Toplama günü">
            {formatDate(record.collectionDate)} · {sessionLabel(record.session)}
          </Descriptions.Item>
          <Descriptions.Item label="Geçerli miktar">
            <strong>{formatQuantity(record.kg)} kg</strong>
            {corrected && (
              <Tag color="orange" style={{ marginLeft: 8 }}>
                Düzeltildi
              </Tag>
            )}
          </Descriptions.Item>
          <Descriptions.Item label="Okunan değer">
            {formatQuantity(record.readKg)} kg
          </Descriptions.Item>
          <Descriptions.Item label="Düzeltilmiş değer">
            {corrected ? `${formatQuantity(record.correctedKg)} kg` : '-'}
          </Descriptions.Item>
          <Descriptions.Item label="Kaynak">{sourceLabel(record.source)}</Descriptions.Item>
          <Descriptions.Item label="Ölçüm zamanı">
            {formatDateTime(record.measuredAt)}
          </Descriptions.Item>
          <Descriptions.Item label="Kaydı giren">{record.collectorName ?? '-'}</Descriptions.Item>
          <Descriptions.Item label="Sisteme girildi">
            {formatDateTime(record.createdAt)}
          </Descriptions.Item>
          <Descriptions.Item label="Güzergah">
            {record.isOffRoute ? <Tag color="gold">Güzergah dışı</Tag> : 'Güzergah içi'}
          </Descriptions.Item>
          <Descriptions.Item label="Dönem">
            {isPeriodClosed ? <Tag>Kapalı (düzeltilemez)</Tag> : <Tag color="green">Açık</Tag>}
          </Descriptions.Item>
          {unitPrice !== null && (
            <Descriptions.Item label="Birim fiyat">{formatUnitPrice(unitPrice)}</Descriptions.Item>
          )}
          {amount !== null && (
            <Descriptions.Item label="Tutar">
              <Money value={amount} />
            </Descriptions.Item>
          )}
        </Descriptions>
        {!canCorrect && !isPeriodClosed && (
          <div style={{ color: '#8c8c8c', fontSize: 12, marginTop: 8 }}>
            Bu kaydı düzeltme yetkiniz yok ya da düzeltme süresi geçti.
          </div>
        )}
      </Card>
      <Card title="Düzeltme geçmişi">
        <Table<MilkCorrectionDto>
          rowKey="revision"
          size="small"
          pagination={false}
          dataSource={corrections}
          locale={{ emptyText: 'Bu kayıt düzeltilmemiş' }}
          columns={[
            { title: 'Zaman', dataIndex: 'correctedAt', render: formatDateTime },
            {
              title: 'Değişiklik',
              render: (_, c) => `${formatQuantity(c.oldKg)} → ${formatQuantity(c.newKg)} kg`,
            },
            { title: 'Düzelten', dataIndex: 'correctedByName' },
            ...(showReason
              ? [
                  {
                    title: 'Gerekçe',
                    dataIndex: 'reason',
                    render: (v: string | null) => v ?? '-',
                  },
                ]
              : []),
          ]}
        />
      </Card>
      {canCorrect && (
        <CorrectMilkModal record={record} open={correcting} onClose={() => setCorrecting(false)} />
      )}
    </Space>
  );
}
