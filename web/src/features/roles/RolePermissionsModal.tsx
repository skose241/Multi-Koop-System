import { App, Alert, Checkbox, Modal, Tooltip, Typography } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useMemo, useState } from 'react';
import {
  useListPermissions,
  useSetRolePermissions,
} from '../../api/generated/endpoints/kimlik-ve-yetki/kimlik-ve-yetki';
import type { PermissionDto, RoleDetailDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { describeError } from '../../lib/errorMessages';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { permissionEditable } from './roleRules';

export function RolePermissionsModal({
  role,
  onClose,
}: {
  role: RoleDetailDto | null;
  onClose: () => void;
}) {
  const { hasPermission, refreshMe } = useAuth();
  const client = useQueryClient();
  const { message } = App.useApp();
  const { data: catalog, isPending } = useListPermissions({ query: { enabled: !!role } });
  const save = useSetRolePermissions();
  // Seçim, rol (ya da kayıtlı paketi) değişince yeniden başlatılır: state "anahtar değişince sıfırla" kalıbıyla tutulur.
  const sourceKey = role ? `${role.id}|${role.permissions.join(',')}` : '';
  const [state, setState] = useState<{ key: string; selected: Set<string> }>({
    key: sourceKey,
    selected: new Set(role?.permissions ?? []),
  });
  const [error, setError] = useState<string | null>(null);
  if (state.key !== sourceKey) {
    setState({ key: sourceKey, selected: new Set(role?.permissions ?? []) });
    setError(null);
  }
  const selected = state.selected;

  const groups = useMemo(() => {
    const map = new Map<string, PermissionDto[]>();
    for (const p of catalog?.data ?? []) {
      map.set(p.group, [...(map.get(p.group) ?? []), p]);
    }
    return [...map.entries()];
  }, [catalog]);

  const toggle = (code: string, checked: boolean) =>
    setState((prev) => {
      const next = new Set(prev.selected);
      if (checked) next.add(code);
      else next.delete(code);
      return { ...prev, selected: next };
    });

  const onSave = async () => {
    if (!role) return;
    setError(null);
    try {
      // Kullanıcının düzenleyemediği (kilitli) izinler olduğu gibi gönderilir; sunucu paketi tamamen değiştirir.
      await save.mutateAsync({ id: role.id, data: { permissions: [...selected] } });
      void message.success('İzin paketi güncellendi.');
      await invalidateByPrefix(client, '/api/roles');
      await invalidateByPrefix(client, '/api/users');
      await refreshMe();
      onClose();
    } catch (e) {
      setError(describeError(e, 'İzin paketi kaydedilemedi.'));
    }
  };

  return (
    <Modal
      open={!!role}
      title={role ? `${role.name} - izin paketi` : ''}
      width={720}
      okText="Kaydet"
      cancelText="Vazgeç"
      onCancel={onClose}
      onOk={() => void onSave()}
      confirmLoading={save.isPending}
      destroyOnHidden
    >
      {role && (
        <>
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 12 }}
            message="Mali izinleri yalnızca yönetim kurulu, mali olmayan izinleri yalnızca sistem sahibi düzenler. Kilitli kutular sizin yetkinizde değildir; mevcut hâlleriyle korunur."
          />
          {role.isFinancial && (
            <Alert
              type="warning"
              showIcon
              style={{ marginBottom: 12 }}
              message="Bu rol mali rol sayılır (en az bir mali izin içeriyor)."
            />
          )}
          {error && <Alert type="error" showIcon style={{ marginBottom: 12 }} message={error} />}
          {isPending && <Typography.Text>İzinler yükleniyor...</Typography.Text>}
          {groups.map(([group, perms]) => (
            <div key={group} style={{ marginBottom: 12 }}>
              <Typography.Text strong>{group}</Typography.Text>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginTop: 4 }}>
                {perms.map((p) => {
                  const edit = permissionEditable(p, role, hasPermission);
                  return (
                    <Tooltip key={p.code} title={edit.allowed ? undefined : edit.reason}>
                      <span>
                        <Checkbox
                          checked={selected.has(p.code)}
                          disabled={!edit.allowed}
                          onChange={(e) => toggle(p.code, e.target.checked)}
                        >
                          {p.name}
                          {p.isFinancial && <span style={{ color: '#d48806' }}> (mali)</span>}
                        </Checkbox>
                      </span>
                    </Tooltip>
                  );
                })}
              </div>
            </div>
          ))}
        </>
      )}
    </Modal>
  );
}
