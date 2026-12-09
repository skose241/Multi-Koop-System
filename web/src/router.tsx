import { lazy } from 'react';
import { createBrowserRouter, createMemoryRouter, type RouteObject } from 'react-router-dom';
import { RedirectIfAuthenticated, RequireAuth, RequirePermissions } from './auth/RouteGuards';
import {
  AUDIT_ANY,
  HOUSEHOLD_VIEW_ANY,
  LEDGER_VIEW_ANY,
  P,
  ROLES_ANY,
  SETTLEMENT_VIEW_ANY,
  USERS_ANY,
} from './auth/permissions';
import { AppLayout } from './layout/AppLayout';

// Sayfalar route bazlı lazy yüklenir (ana paket küçük kalsın).
const SystemStatusPage = lazy(() => import('./pages/SystemStatusPage'));
const NotFoundPage = lazy(() => import('./pages/NotFoundPage'));
const LoginPage = lazy(() => import('./features/auth/LoginPage'));
const OtpPinPage = lazy(() => import('./features/auth/OtpPinPage'));
const ChangePinPage = lazy(() => import('./features/auth/ChangePinPage'));
const HouseholdListPage = lazy(() => import('./features/households/HouseholdListPage'));
const HouseholdDetailPage = lazy(() => import('./features/households/HouseholdDetailPage'));
const MemberImportPage = lazy(() => import('./features/households/import/MemberImportPage'));
const BalancesPage = lazy(() => import('./features/ledger/BalancesPage'));
const StatementPage = lazy(() => import('./features/ledger/StatementPage'));
const OpeningBalanceImportPage = lazy(() => import('./features/ledger/OpeningBalanceImportPage'));
const PricesPage = lazy(() => import('./features/prices/PricesPage'));
const PeriodsPage = lazy(() => import('./features/settlement/PeriodsPage'));
const SettlementPage = lazy(() => import('./features/settlement/SettlementPage'));
const PayoutPage = lazy(() => import('./features/settlement/PayoutPage'));
const UsersPage = lazy(() => import('./features/users/UsersPage'));
const RolesPage = lazy(() => import('./features/roles/RolesPage'));
const AuditLogPage = lazy(() => import('./features/audit/AuditLogPage'));
const NotificationsPage = lazy(() => import('./features/notifications/NotificationsPage'));

const guard = (anyOf: readonly string[], element: React.ReactNode) => (
  <RequirePermissions anyOf={anyOf}>{element}</RequirePermissions>
);

export const routes: RouteObject[] = [
  {
    element: <RedirectIfAuthenticated />,
    children: [
      { path: '/giris', element: <LoginPage /> },
      { path: '/giris/ilk-giris', element: <OtpPinPage /> },
    ],
  },
  {
    element: <RequireAuth />,
    children: [
      {
        path: '/',
        element: <AppLayout />,
        children: [
          { index: true, element: <SystemStatusPage /> },
          { path: 'haneler', element: guard(HOUSEHOLD_VIEW_ANY, <HouseholdListPage />) },
          {
            path: 'haneler/ice-aktar',
            element: guard([P.HouseholdsImport], <MemberImportPage />),
          },
          { path: 'haneler/:id', element: guard(HOUSEHOLD_VIEW_ANY, <HouseholdDetailPage />) },
          { path: 'cari-hesap', element: guard([P.LedgerView], <BalancesPage />) },
          {
            path: 'cari-hesap/acilis-bakiyesi',
            element: guard([P.LedgerOpeningBalanceImport], <OpeningBalanceImportPage />),
          },
          {
            path: 'cari-hesap/:householdId',
            element: guard(LEDGER_VIEW_ANY, <StatementPage />),
          },
          { path: 'cari-hesabim', element: guard([P.LedgerViewOwn], <StatementPage own />) },
          { path: 'fiyatlar', element: <PricesPage /> },
          { path: 'donemler', element: guard(SETTLEMENT_VIEW_ANY, <PeriodsPage />) },
          { path: 'donemler/:periodId', element: guard(SETTLEMENT_VIEW_ANY, <SettlementPage />) },
          { path: 'odemeler', element: guard([P.SettlementPayoutRecord], <PayoutPage />) },
          { path: 'kullanicilar', element: guard(USERS_ANY, <UsersPage />) },
          { path: 'roller', element: guard(ROLES_ANY, <RolesPage />) },
          { path: 'islem-kayitlari', element: guard(AUDIT_ANY, <AuditLogPage />) },
          { path: 'bildirimler', element: <NotificationsPage /> },
          { path: 'pin-degistir', element: <ChangePinPage /> },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
];

export const createAppRouter = () => createBrowserRouter(routes);
export const createTestRouter = (initialEntries: string[] = ['/']) =>
  createMemoryRouter(routes, { initialEntries });
