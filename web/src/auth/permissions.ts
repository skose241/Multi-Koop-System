/** Backend `PermissionCatalog` kodları (yalnızca web panelinin kullandıkları). */
export const P = {
  HouseholdsView: 'Households.View',
  HouseholdsViewBasic: 'Households.View.Basic',
  HouseholdsViewOwn: 'Households.View.Own',
  HouseholdsManage: 'Households.Manage',
  HouseholdsImport: 'Households.Import',
  HouseholdsDeactivate: 'Households.Deactivate',
  HouseholdsOtpQuotaReset: 'Households.OtpQuota.Reset',
  HouseholdsChangeChannel: 'Households.NotificationChannel.Change',
  HouseholdsChangeChannelOwn: 'Households.NotificationChannel.Change.Own',
  UsersManage: 'Users.Manage',
  UsersFinancialRolesManage: 'Users.FinancialRoles.Manage',
  RolesManage: 'Roles.Manage',
  RolesFinancialPermissionsManage: 'Roles.FinancialPermissions.Manage',
  AuditView: 'Audit.View',
  AuditViewTechnical: 'Audit.View.Technical',
  LedgerView: 'Ledger.View',
  LedgerViewOwn: 'Ledger.View.Own',
  LedgerOpeningBalanceImport: 'Ledger.OpeningBalance.Import',
  LedgerEntryReverse: 'Ledger.Entry.Reverse',
  PricesManage: 'Prices.Manage',
  SettlementPrepare: 'Settlement.Prepare',
  SettlementApprove: 'Settlement.Approve',
  SettlementPayoutRecord: 'Settlement.Payout.Record',
  SettlementPeriodSettingsManage: 'Settlement.PeriodSettings.Manage',
  MilkView: 'Milk.Record.View',
  MilkViewOwn: 'Milk.Record.View.Own',
  MilkRecordCreate: 'Milk.Record.Create',
  MilkRecordCorrectOwn: 'Milk.Record.CorrectOwn',
  MilkRecordCorrectAny: 'Milk.Record.CorrectAny',
  MilkRoutesManage: 'Milk.Routes.Manage',
  ReportsView: 'Reports.View',
  VetAnimalsViewOwn: 'Vet.Animals.View.Own',
  VetAnimalsManage: 'Vet.Animals.Manage',
  VetRecordsViewOwn: 'Vet.Records.View.Own',
  VetRecordsView: 'Vet.Records.View',
  VetRecordsManage: 'Vet.Records.Manage',
  VetMarkPaid: 'Vet.Records.MarkPaid',
  VetPricesManage: 'Vet.Prices.Manage',
  VetCustomersManage: 'Vet.Customers.Manage',
  VetReportsView: 'Vet.Reports.View',
  CreditSaleCreate: 'Credit.Sale.Create',
  CreditSaleCreateAnyDate: 'Credit.Sale.CreateAnyDate',
  AdvanceRequestOwn: 'Advance.Request.Own',
  AdvanceRequest: 'Advance.Request',
  AdvanceApprove: 'Advance.Approve',
  AdvancePayout: 'Advance.Payout',
  CashDayManage: 'Cash.Day.Manage',
  CashMovementCreate: 'Cash.Movement.Create',
  CashReportView: 'Cash.Report.View',
  WaterRequest: 'Water.Request',
  WaterApprove: 'Water.Approve',
  MachineRequest: 'Machine.Request',
  MachineApprove: 'Machine.Approve',
  ReservationsRulesManage: 'Reservations.Rules.Manage',
} as const;

export const HOUSEHOLD_VIEW_ANY = [P.HouseholdsView, P.HouseholdsViewBasic, P.HouseholdsViewOwn];
export const USERS_ANY = [P.UsersManage, P.UsersFinancialRolesManage];
export const ROLES_ANY = [P.RolesManage, P.RolesFinancialPermissionsManage];
export const AUDIT_ANY = [P.AuditView, P.AuditViewTechnical];

export const LEDGER_VIEW_ANY = [P.LedgerView, P.LedgerViewOwn];
/** Dönem listesi ve hakediş görünümü (sunucudaki izin kümesiyle aynı). */
export const SETTLEMENT_VIEW_ANY = [P.LedgerView, P.SettlementPrepare, P.SettlementApprove];

/** Süt kaydı girebilenler (toplayıcı ya da muhasebe). */
export const MILK_ENTRY_ANY = [P.MilkRecordCreate, P.MilkRecordCorrectAny];
/** Süt kayıtlarını ya da yalnızca kendi hanesinin kayıtlarını görenler. */
export const MILK_VIEW_ANY = [P.MilkView, P.MilkViewOwn];

/** Çiftçi: kendi hanesinin hayvanları ya da veteriner işlemleri. */
export const MY_ANIMALS_ANY = [P.VetAnimalsViewOwn, P.VetRecordsViewOwn];

/** Veresiye satış listesi: giren kasiyer ya da cari hesabı görenler. */
export const CREDIT_SALES_ANY = [P.CreditSaleCreate, P.CreditSaleCreateAnyDate, P.LedgerView];
/** Veresiye giriş formunu görenler (kasiyer: 2 gün sınırı; muhasebe: açık dönem içinde sınırsız). */
export const CREDIT_SALE_ENTRY_ANY = [P.CreditSaleCreate, P.CreditSaleCreateAnyDate];
/** Avans listesi/ayrıntısı (sunucudaki izin kümesiyle aynı). */
export const ADVANCE_VIEW_ANY = [
  P.AdvanceRequestOwn,
  P.AdvanceRequest,
  P.AdvanceApprove,
  P.AdvancePayout,
  P.LedgerView,
];
/** Kasayı işletenler (gün aç/kapat, elle hareket). */
export const CASH_OPERATE_ANY = [P.CashDayManage, P.CashMovementCreate];
/** Kasa raporları (gün listesi ve ayrıntısı). */
export const CASH_REPORT_ANY = [P.CashReportView, P.CashDayManage];
/** Avans ayarını görenler (değiştirmek için ayrıca Settlement.PeriodSettings.Manage gerekir). */
export const ADVANCE_SETTINGS_ANY = [
  P.AdvanceApprove,
  P.AdvancePayout,
  P.SettlementPeriodSettingsManage,
];

/** Rezervasyon ekranlarını görenler: talep alan/onaylayan personel ve (salt okur) yönetim kurulu. */
export const RESERVATION_STAFF_ANY = [
  P.WaterRequest,
  P.WaterApprove,
  P.MachineRequest,
  P.MachineApprove,
  P.ReservationsRulesManage,
];
/** Havuz durumu ekranı (sunucudaki havuz listesi izin kümesiyle aynı). */
export const POOLS_VIEW_ANY = [P.WaterRequest, P.WaterApprove, P.ReservationsRulesManage];
