import { lazy } from 'react';
import { createBrowserRouter, createMemoryRouter, type RouteObject } from 'react-router-dom';
import { RedirectIfAuthenticated, RequireAuth, RequirePermissions } from './auth/RouteGuards';
import {
  ADVANCE_VIEW_ANY,
  AUDIT_ANY,
  CASH_OPERATE_ANY,
  CASH_REPORT_ANY,
  CREDIT_SALES_ANY,
  HOUSEHOLD_VIEW_ANY,
  LEDGER_VIEW_ANY,
  MILK_ENTRY_ANY,
  MILK_VIEW_ANY,
  MY_ANIMALS_ANY,
  P,
  POOLS_VIEW_ANY,
  RESERVATION_STAFF_ANY,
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
const MilkDailyListPage = lazy(() => import('./features/milk/DailyListPage'));
const MilkMyRoutePage = lazy(() => import('./features/milk/MyRoutePage'));
const MilkRecordEntryPage = lazy(() => import('./features/milk/RecordEntryPage'));
const MilkRecordDetailPage = lazy(() => import('./features/milk/RecordDetailPage'));
const MyMilkPage = lazy(() => import('./features/milk/MyMilkPage'));
const MilkRoutesPage = lazy(() => import('./features/milk/RoutesPage'));
const MilkRouteDetailPage = lazy(() => import('./features/milk/RouteDetailPage'));
const MilkReconciliationPage = lazy(() => import('./features/milk/ReconciliationPage'));
const VetRecordListPage = lazy(() => import('./features/vet/RecordListPage'));
const VetNewRecordPage = lazy(() => import('./features/vet/NewRecordPage'));
const VetRecordDetailPage = lazy(() => import('./features/vet/RecordDetailPage'));
const VetPaymentPage = lazy(() => import('./features/vet/PaymentPage'));
const VetCustomersPage = lazy(() => import('./features/vet/CustomersPage'));
const VetAnimalsPage = lazy(() => import('./features/vet/AnimalsPage'));
const VetAnimalDetailPage = lazy(() => import('./features/vet/AnimalDetailPage'));
const VetPriceListPage = lazy(() => import('./features/vet/PriceListPage'));
const VetIncomePage = lazy(() => import('./features/vet/IncomePage'));
const VetUpcomingChecksPage = lazy(() => import('./features/vet/UpcomingChecksPage'));
const MyAnimalsPage = lazy(() => import('./features/vet/MyAnimalsPage'));
const MyAnimalDetailPage = lazy(() => import('./features/vet/MyAnimalDetailPage'));
const CreditSalesPage = lazy(() => import('./features/shop/CreditSalesPage'));
const AdvanceListPage = lazy(() => import('./features/advance/AdvanceListPage'));
const AdvanceDetailPage = lazy(() => import('./features/advance/AdvanceDetailPage'));
const CashPage = lazy(() => import('./features/cash/CashPage'));
const CashReportsPage = lazy(() => import('./features/cash/CashReportsPage'));
const CashDayDetailPage = lazy(() => import('./features/cash/CashDayDetailPage'));
const ReservationListPage = lazy(() => import('./features/reservations/ReservationListPage'));
const ReservationCalendarPage = lazy(
  () => import('./features/reservations/ReservationCalendarPage'),
);
const ReservationUsagePage = lazy(() => import('./features/reservations/ReservationUsagePage'));
const ReservationDetailPage = lazy(() => import('./features/reservations/ReservationDetailPage'));
const PoolsPage = lazy(() => import('./features/reservations/PoolsPage'));
const ReservationDefinitionsPage = lazy(
  () => import('./features/reservations/ReservationDefinitionsPage'),
);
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
          { path: 'sut/gunluk', element: guard([P.MilkView], <MilkDailyListPage />) },
          { path: 'sut/listem', element: guard([P.MilkRecordCreate], <MilkMyRoutePage />) },
          { path: 'sut/kayit', element: guard(MILK_ENTRY_ANY, <MilkRecordEntryPage />) },
          { path: 'sut/kayitlar/:id', element: guard(MILK_VIEW_ANY, <MilkRecordDetailPage />) },
          { path: 'sut/guzergahlar', element: guard([P.MilkRoutesManage], <MilkRoutesPage />) },
          {
            path: 'sut/guzergahlar/:id',
            element: guard([P.MilkRoutesManage], <MilkRouteDetailPage />),
          },
          { path: 'sut/mutabakat', element: guard([P.ReportsView], <MilkReconciliationPage />) },
          { path: 'sutum', element: guard([P.MilkViewOwn], <MyMilkPage />) },
          { path: 'veteriner/islemler', element: guard([P.VetRecordsView], <VetRecordListPage />) },
          {
            path: 'veteriner/islemler/yeni',
            element: guard([P.VetRecordsManage], <VetNewRecordPage />),
          },
          {
            path: 'veteriner/islemler/:id',
            element: guard([P.VetRecordsView], <VetRecordDetailPage />),
          },
          { path: 'veteriner/odemeler', element: guard([P.VetMarkPaid], <VetPaymentPage />) },
          {
            path: 'veteriner/musteriler',
            element: guard([P.VetCustomersManage], <VetCustomersPage />),
          },
          { path: 'veteriner/hayvanlar', element: guard([P.VetAnimalsManage], <VetAnimalsPage />) },
          {
            path: 'veteriner/hayvanlar/:id',
            element: guard([P.VetAnimalsManage], <VetAnimalDetailPage />),
          },
          { path: 'veteriner/fiyatlar', element: guard([P.VetPricesManage], <VetPriceListPage />) },
          { path: 'veteriner/gelir', element: guard([P.VetReportsView], <VetIncomePage />) },
          {
            path: 'veteriner/kontroller',
            element: guard([P.VetRecordsView], <VetUpcomingChecksPage />),
          },
          { path: 'hayvanlarim', element: guard(MY_ANIMALS_ANY, <MyAnimalsPage />) },
          {
            path: 'hayvanlarim/:id',
            element: guard([P.VetAnimalsViewOwn], <MyAnimalDetailPage />),
          },
          { path: 'veresiye', element: guard(CREDIT_SALES_ANY, <CreditSalesPage />) },
          { path: 'avans', element: guard(ADVANCE_VIEW_ANY, <AdvanceListPage />) },
          { path: 'avans/:id', element: guard(ADVANCE_VIEW_ANY, <AdvanceDetailPage />) },
          { path: 'kasa', element: guard(CASH_OPERATE_ANY, <CashPage />) },
          { path: 'kasa/raporlar', element: guard(CASH_REPORT_ANY, <CashReportsPage />) },
          { path: 'kasa/raporlar/:id', element: guard(CASH_REPORT_ANY, <CashDayDetailPage />) },
          {
            path: 'rezervasyonlar',
            element: guard(RESERVATION_STAFF_ANY, <ReservationListPage />),
          },
          {
            path: 'rezervasyonlar/takvim',
            element: guard(RESERVATION_STAFF_ANY, <ReservationCalendarPage />),
          },
          {
            path: 'rezervasyonlar/kullanim',
            element: guard(RESERVATION_STAFF_ANY, <ReservationUsagePage />),
          },
          { path: 'rezervasyonlar/havuzlar', element: guard(POOLS_VIEW_ANY, <PoolsPage />) },
          {
            path: 'rezervasyonlar/tanimlar',
            element: guard([P.ReservationsRulesManage], <ReservationDefinitionsPage />),
          },
          {
            path: 'rezervasyonlar/:id',
            element: guard(RESERVATION_STAFF_ANY, <ReservationDetailPage />),
          },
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
