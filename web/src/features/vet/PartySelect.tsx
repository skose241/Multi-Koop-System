import { PlusOutlined } from '@ant-design/icons';
import { Button, Segmented, Select, Space } from 'antd';
import { useState } from 'react';
import { useListVetCustomers } from '../../api/generated/endpoints/veteriner/veteriner';
import type { VetPartyKind } from '../../api/generated/model';
import { useDebounced } from '../../lib/useDebounced';
import { HouseholdSearchSelect } from '../milk/HouseholdSearchSelect';
import { CustomerFormModal } from './CustomerFormModal';

export interface PartyChoice {
  kind: VetPartyKind;
  id: string;
  label: string;
}

/** Müşteri seçimi: üye (hane) araması ya da üye dışı müşteri araması/oluşturma. */
export function PartySelect({
  value,
  onChange,
  allowCreate = false,
  disabled,
}: {
  value: PartyChoice | null;
  onChange: (p: PartyChoice | null) => void;
  allowCreate?: boolean;
  disabled?: boolean;
}) {
  const [kind, setKind] = useState<VetPartyKind>(value?.kind ?? 'Household');
  const [text, setText] = useState('');
  const search = useDebounced(text.trim());
  const [createOpen, setCreateOpen] = useState(false);
  const customers = useListVetCustomers(
    { ...(search ? { search } : {}), pageSize: 20 },
    { query: { enabled: kind === 'Customer' } },
  );

  return (
    <Space orientation="vertical" size={8} style={{ display: 'flex' }}>
      <Segmented<VetPartyKind>
        disabled={disabled}
        options={[
          { value: 'Household', label: 'Üye (hane)' },
          { value: 'Customer', label: 'Üye dışı müşteri' },
        ]}
        value={kind}
        onChange={(k) => {
          setKind(k);
          onChange(null);
        }}
      />
      {kind === 'Household' ? (
        <HouseholdSearchSelect
          value={value?.kind === 'Household' ? value : null}
          onChange={(h) => onChange(h ? { kind: 'Household', ...h } : null)}
        />
      ) : (
        <Space wrap>
          <Select
            showSearch={{ filterOption: false, onSearch: setText }}
            allowClear
            disabled={disabled}
            style={{ width: 320 }}
            placeholder="Müşteri adı ya da telefonu ile arayın"
            aria-label="Üye dışı müşteri"
            value={value?.kind === 'Customer' ? value.id : undefined}
            labelRender={() => value?.label}
            loading={customers.isFetching}
            options={(customers.data?.data.items ?? [])
              .filter((c) => c.isActive)
              .map((c) => ({ value: c.id, label: `${c.name} · ${c.phone}` }))}
            notFoundContent="Müşteri bulunamadı"
            onChange={(id: string | undefined, option) => {
              const label = Array.isArray(option) ? '' : String(option?.label ?? '');
              onChange(id ? { kind: 'Customer', id, label } : null);
            }}
          />
          {allowCreate && (
            <Button icon={<PlusOutlined />} disabled={disabled} onClick={() => setCreateOpen(true)}>
              Yeni müşteri
            </Button>
          )}
        </Space>
      )}
      {allowCreate && (
        <CustomerFormModal
          open={createOpen}
          customer={null}
          onClose={() => setCreateOpen(false)}
          onSaved={(c) => onChange({ kind: 'Customer', id: c.id, label: `${c.name} · ${c.phone}` })}
        />
      )}
    </Space>
  );
}
