import { Alert, Card } from 'antd';
import { useAuth } from '../../auth/AuthContext';
import { HouseholdMilkReport } from './HouseholdMilkReport';

/** `/sutum`: çiftçinin kendi hanesinin süt kayıtları. */
export default function MyMilkPage() {
  const { me } = useAuth();
  if (!me?.householdId) {
    return <Alert type="info" showIcon title="Hesabınıza bağlı bir hane bulunmuyor." />;
  }
  return (
    <Card title="Sütüm">
      <HouseholdMilkReport householdId={me.householdId} />
    </Card>
  );
}
