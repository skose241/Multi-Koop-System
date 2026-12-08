import { App, Alert, Checkbox, Modal, Tooltip } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import {
  useAssignRole,
  useListRoles,
  useRemoveRole,
} from '../../api/generated/endpoints/kimlik-ve-yetki/kimlik-ve-yetki';
import type { UserDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { describeError } from '../../lib/errorMessages';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { roleAssignability } from '../roles/roleRules';

export function UserRolesModal({ user, onClose }: { user: UserDto | null; onClose: () => void }) {
  const { hasPermission, refreshMe } = useAuth();
  const client = useQueryClient();
  const { message } = App.useApp();
  const { data: roles, isPending } = useListRoles({ query: { enabled: !!user } });
  const assign = useAssignRole();
  const remove = useRemoveRole();
  const [error, setError] = useState<string | null>(null);

  const change = async (roleId: string, checked: boolean) => {
    if (!user) return;
    setError(null);
    try {
      if (checked) await assign.mutateAsync({ id: user.id, roleId });
      else await remove.mutateAsync({ id: user.id, roleId });
      await invalidateByPrefix(client, '/api/users');
      await refreshMe();
      void message.success(checked ? 'Rol atandı.' : 'Rol kaldırıldı.');
    } catch (e) {
      setError(describeError(e, 'Rol değişikliği yapılamadı.'));
    }
  };

  const busy = assign.isPending || remove.isPending;

  return (
    <Modal
      open={!!user}
      title={user ? `${user.fullName} - roller` : ''}
      footer={null}
      onCancel={onClose}
      destroyOnHidden
      loading={isPending}
    >
      {user && (
        <>
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 12 }}
            message="Mali rolleri yalnızca yönetim kurulu, mali olmayan rolleri yalnızca sistem sahibi atar. Sistem sahibi rolüne sahip kullanıcıya mali rol atanamaz."
          />
          {error && <Alert type="error" showIcon style={{ marginBottom: 12 }} message={error} />}
          <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
            {(roles?.data ?? []).map((role) => {
              const assigned = user.roles.some((r) => r.id === role.id);
              const rule = roleAssignability(role, user.roles, hasPermission, assigned);
              return (
                <Tooltip key={role.id} title={rule.allowed ? undefined : rule.reason}>
                  <span>
                    <Checkbox
                      checked={assigned}
                      disabled={!rule.allowed || busy}
                      onChange={(e) => void change(role.id, e.target.checked)}
                    >
                      {role.name}
                      {role.isFinancial && <span style={{ color: '#d48806' }}> (mali rol)</span>}
                    </Checkbox>
                  </span>
                </Tooltip>
              );
            })}
          </div>
        </>
      )}
    </Modal>
  );
}
