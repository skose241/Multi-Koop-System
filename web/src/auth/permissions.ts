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
} as const;

export const HOUSEHOLD_VIEW_ANY = [P.HouseholdsView, P.HouseholdsViewBasic, P.HouseholdsViewOwn];
export const USERS_ANY = [P.UsersManage, P.UsersFinancialRolesManage];
export const ROLES_ANY = [P.RolesManage, P.RolesFinancialPermissionsManage];
export const AUDIT_ANY = [P.AuditView, P.AuditViewTechnical];
