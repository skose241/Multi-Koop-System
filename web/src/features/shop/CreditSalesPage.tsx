import { Space } from 'antd';
import { useAuth } from '../../auth/AuthContext';
import { CREDIT_SALE_ENTRY_ANY } from '../../auth/permissions';
import { CreditSaleForm } from './CreditSaleForm';
import { CreditSaleList } from './CreditSaleList';

/** Veresiye satış: giriş formu (Credit.Sale.Create) ve satış listesi. */
export default function CreditSalesPage() {
  const { hasAnyPermission } = useAuth();
  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      {hasAnyPermission(CREDIT_SALE_ENTRY_ANY) && <CreditSaleForm />}
      <CreditSaleList />
    </Space>
  );
}
