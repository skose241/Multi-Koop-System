import { useQueryClient } from '@tanstack/react-query';
import type { ResourceKind } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { P } from '../../auth/permissions';
import { invalidateByPrefix } from '../../lib/queryHelpers';

/** İzne göre yetenekler (rol adına göre değil). Yönetim kurulu (Rules.Manage) yalnızca görür; işlem izni vermez. */
export function useReservationAccess() {
  const { hasPermission, hasAnyPermission } = useAuth();
  const canRequest = (kind: ResourceKind) =>
    hasPermission(kind === 'Well' ? P.WaterRequest : P.MachineRequest);
  const canApprove = (kind: ResourceKind) =>
    hasPermission(kind === 'Well' ? P.WaterApprove : P.MachineApprove);
  return {
    canRequest,
    canApprove,
    canRequestAny: canRequest('Well') || canRequest('Machine'),
    canApproveAny: canApprove('Well') || canApprove('Machine'),
    canManageRules: hasPermission(P.ReservationsRulesManage),
    canSetPoolStatus: hasPermission(P.WaterApprove),
    /** Hiçbir işlem izni yok: yalnızca okur (yönetim kurulu). */
    readOnly: !hasAnyPermission([
      P.WaterRequest,
      P.WaterApprove,
      P.MachineRequest,
      P.MachineApprove,
    ]),
  };
}

/** Rezervasyon işleminden sonra liste, takvim, havuz, cari hesap ve hakediş sorguları tazelenir. */
export function useRefreshReservations() {
  const client = useQueryClient();
  return () =>
    Promise.all([
      invalidateByPrefix(client, '/api/reservations'),
      invalidateByPrefix(client, '/api/ledger'),
      invalidateByPrefix(client, '/api/settlement'),
    ]);
}
