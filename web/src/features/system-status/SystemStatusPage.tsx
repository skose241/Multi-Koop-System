import { Alert, Button, Card, Descriptions, Skeleton, Tag, Typography } from 'antd';
import { ApiError } from '../../api/errors';
import { useHealthStatus } from './useHealthStatus';

function errorMessage(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.isNetworkError) {
      return 'Sunucuya ulaşılamadı. İnternet bağlantınızı veya API adresini kontrol edin.';
    }
    if (error.status >= 500)
      return 'Sunucu bir hata ile karşılaştı. Lütfen daha sonra tekrar deneyin.';
    return error.detail ?? error.title ?? 'İstek başarısız oldu.';
  }
  return 'Beklenmeyen bir hata oluştu.';
}

export function SystemStatusPage() {
  const { data, error, isPending, isError, isFetching, refetch } = useHealthStatus();

  return (
    <Card
      title="Sistem Durumu"
      extra={
        <Button onClick={() => void refetch()} loading={isFetching && !isPending}>
          Yenile
        </Button>
      }
    >
      {isPending && <Skeleton active />}
      {isError && (
        <Alert
          type="error"
          showIcon
          message="Sistem durumu alınamadı"
          description={errorMessage(error)}
        />
      )}
      {data && (
        <>
          {data.database !== 'ok' && (
            <Alert
              type="warning"
              showIcon
              style={{ marginBottom: 16 }}
              message="Veritabanına erişilemiyor"
              description="API çalışıyor ancak veritabanı şu anda kullanılamıyor."
            />
          )}
          <Descriptions column={1} bordered>
            <Descriptions.Item label="API">
              {data.status === 'ok' ? (
                <Tag color="success">Çalışıyor</Tag>
              ) : (
                <Tag color="error">Sorunlu</Tag>
              )}
            </Descriptions.Item>
            <Descriptions.Item label="Veritabanı">
              {data.database === 'ok' ? (
                <Tag color="success">Bağlı</Tag>
              ) : (
                <Tag color="error">Erişilemiyor</Tag>
              )}
            </Descriptions.Item>
            <Descriptions.Item label="Sürüm">
              <Typography.Text code>{data.version || '-'}</Typography.Text>
            </Descriptions.Item>
          </Descriptions>
        </>
      )}
    </Card>
  );
}
