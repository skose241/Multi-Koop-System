import { Select } from 'antd';
import { useState } from 'react';
import { useListHouseholds } from '../../api/generated/endpoints/haneler/haneler';
import { useDebounced } from '../../lib/useDebounced';

export interface HouseholdChoice {
  id: string;
  label: string;
}

/** Üye no ya da ada göre aktif hane arama (en az 2 karakter). */
export function HouseholdSearchSelect({
  value,
  onChange,
  placeholder = 'Üye no ya da hane adı ile arayın',
  ariaLabel = 'Hane',
}: {
  value: HouseholdChoice | null;
  onChange: (choice: HouseholdChoice | null) => void;
  placeholder?: string;
  ariaLabel?: string;
}) {
  const [text, setText] = useState('');
  const search = useDebounced(text.trim());
  const enabled = search.length >= 2;
  const { data, isFetching } = useListHouseholds(
    { search, status: 'Active', pageSize: 20 },
    { query: { enabled } },
  );
  const options = enabled
    ? (data?.data.items ?? []).map((h) => ({
        value: h.id,
        label: `${h.memberNo} · ${h.displayName}`,
      }))
    : [];

  return (
    <Select
      showSearch={{ filterOption: false, onSearch: setText }}
      allowClear
      style={{ width: 320 }}
      placeholder={placeholder}
      aria-label={ariaLabel}
      value={value ? value.id : undefined}
      labelRender={() => value?.label}
      loading={enabled && isFetching}
      options={options}
      notFoundContent={enabled ? 'Hane bulunamadı' : 'Aramak için en az 2 karakter yazın'}
      onChange={(id: string | undefined, option) => {
        const label = Array.isArray(option) ? '' : String(option?.label ?? '');
        onChange(id ? { id, label } : null);
      }}
    />
  );
}
