import type { PermissionDto, RoleDetailDto, RoleSummaryDto } from '../../api/generated/model';
import { P } from '../../auth/permissions';

type Has = (permission: string) => boolean;

/** Sistem sahibi rolünden çıkarılamayan izinler (backend `RoleSeed.SystemOwnerCorePermissions`). */
export const SYSTEM_OWNER_CORE_PERMISSIONS: readonly string[] = [P.UsersManage, P.RolesManage];

export const FINANCIAL_ROLE_HINT =
  'Mali roller ve mali izinler yalnızca yönetim kurulu tarafından yönetilir.';

/**
 * Kullanıcıya rol atama/kaldırma için arayüz ipucu (asıl zorlama sunucudadır):
 * mali rol -> Users.FinancialRoles.Manage; mali olmayan rol -> Users.Manage.
 * Sistem sahibi tarafı (forbidsFinancialPermissions) taşıyan kullanıcıya mali rol atanamaz.
 */
export function roleAssignability(
  role: RoleSummaryDto,
  userRoles: RoleSummaryDto[],
  has: Has,
  assigned: boolean,
): { allowed: boolean; reason?: string } {
  if (role.isFinancial) {
    if (!has(P.UsersFinancialRolesManage)) return { allowed: false, reason: FINANCIAL_ROLE_HINT };
    const blocksFinancial = userRoles.some((r) => r.forbidsFinancialPermissions);
    if (!assigned && blocksFinancial) {
      return {
        allowed: false,
        reason: 'Sistem sahibi rolüne sahip kullanıcıya mali rol atanamaz.',
      };
    }
    return { allowed: true };
  }
  if (!has(P.UsersManage)) {
    return { allowed: false, reason: 'Mali olmayan rolleri yalnızca sistem sahibi atar.' };
  }
  return { allowed: true };
}

/** Rol paketinde bir izin kutusunun düzenlenebilirliği. */
export function permissionEditable(
  permission: PermissionDto,
  role: RoleDetailDto,
  has: Has,
): { allowed: boolean; reason?: string } {
  // Sistem sahibi rolü = mali izin yasaklı rol; kullanıcı/rol yönetimi izinleri bu rolden çıkarılamaz.
  if (role.forbidsFinancialPermissions && SYSTEM_OWNER_CORE_PERMISSIONS.includes(permission.code)) {
    return {
      allowed: false,
      reason: 'Kullanıcı ve rol yönetimi izinleri sistem sahibi rolünden çıkarılamaz.',
    };
  }
  if (permission.isFinancial) {
    if (role.forbidsFinancialPermissions) {
      return { allowed: false, reason: 'Bu role mali izin eklenemez (sistem sahibi rolü).' };
    }
    if (!has(P.RolesFinancialPermissionsManage)) {
      return { allowed: false, reason: FINANCIAL_ROLE_HINT };
    }
    return { allowed: true };
  }
  if (!has(P.RolesManage)) {
    return { allowed: false, reason: 'Mali olmayan izinleri yalnızca sistem sahibi düzenler.' };
  }
  return { allowed: true };
}
