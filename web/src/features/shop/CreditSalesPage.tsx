import { Space } from 'antd';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { CreditSaleForm } from './CreditSaleForm';
import { CreditSaleList } from './CreditSaleList';

/** Veresiye satış: giriş formu (Credit.Sale.Create) ve satış listesi. */
export default function CreditSalesPage() {
  const { hasPermission } = useAuth();
  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      {hasPermission(P.CreditSaleCreate) && <CreditSaleForm />}
      <CreditSaleList />
    </Space>
  );
}
