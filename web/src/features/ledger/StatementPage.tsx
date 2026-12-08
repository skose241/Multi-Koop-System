import { Alert, Card } from 'antd';
import { Link, useParams } from 'react-router-dom';
import { useGetHousehold } from '../../api/generated/endpoints/haneler/haneler';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { StatementView } from './StatementView';

/** `/cari-hesap/:householdId` (tüm haneler) ve `/cari-hesabim` (kendi hanesi). */
export default function StatementPage({ own = false }: { own?: boolean }) {
  const params = useParams();
  const { me, hasPermission } = useAuth();
  const householdId = own ? (me?.householdId ?? '') : (params.householdId ?? '');
  const canSeeAll = hasPermission(P.LedgerView);

  if (!householdId) {
    return <Alert type="info" showIcon title="Hesabınıza bağlı bir hane bulunmuyor." />;
  }
  return (
    <Card
      title={own ? 'Cari hesabım' : 'Cari hesap dökümü'}
      extra={
        canSeeAll && !own ? (
          <>
            <Link to="/cari-hesap">← Bakiyeler</Link>
          </>
        ) : null
      }
    >
      <HouseholdTitle householdId={householdId} />
      <StatementView householdId={householdId} />
    </Card>
  );
}

function HouseholdTitle({ householdId }: { householdId: string }) {
  const { hasAnyPermission } = useAuth();
  const allowed = hasAnyPermission([P.HouseholdsView, P.HouseholdsViewBasic, P.HouseholdsViewOwn]);
  const { data } = useGetHousehold(householdId, { query: { enabled: allowed } });
  if (!data) return null;
  return (
    <p style={{ fontWeight: 600 }}>
      {data.data.household.displayName} (Üye no: {data.data.household.memberNo})
    </p>
  );
}
