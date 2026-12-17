import { Alert } from 'antd';
import { Link } from 'react-router-dom';
import { useListWaterPools } from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import { useAuth } from '../../auth/AuthContext';
import { POOLS_VIEW_ANY } from '../../auth/permissions';
import { POOL_STATUS_LABEL } from './labels';

/** Havuzda su az ya da yok ise talep ve onay ekranlarında üstte uyarı gösterilir (Yeterli ise hiçbir şey çıkmaz). */
export function PoolsAlert() {
  const { hasAnyPermission } = useAuth();
  const allowed = hasAnyPermission(POOLS_VIEW_ANY);
  const pools = useListWaterPools(undefined, { query: { enabled: allowed } });
  const problem = (pools.data?.data ?? []).filter(
    (p) => p.isActive && p.waterStatus !== 'Sufficient',
  );
  if (!allowed || problem.length === 0) return null;
  const none = problem.some((p) => p.waterStatus === 'None');
  return (
    <Alert
      type={none ? 'error' : 'warning'}
      showIcon
      title="Havuzlarda su uyarısı"
      description={
        <>
          <ul style={{ margin: 0, paddingLeft: 18 }}>
            {problem.map((p) => (
              <li key={p.id}>
                {`${p.name}: su ${POOL_STATUS_LABEL[p.waterStatus].toLowerCase()}`}
                {p.waterStatus === 'None' ? ' (yeni talep alınamaz ve onaylanamaz)' : ''}
              </li>
            ))}
          </ul>
          <Link to="/rezervasyonlar/havuzlar">Havuz durumuna git</Link>
        </>
      }
    />
  );
}
