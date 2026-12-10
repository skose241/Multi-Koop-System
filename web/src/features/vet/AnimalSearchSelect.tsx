import { Select } from 'antd';
import { useState } from 'react';
import { useListVetAnimals } from '../../api/generated/endpoints/veteriner/veteriner';
import { useDebounced } from '../../lib/useDebounced';

export interface AnimalChoice {
  id: string;
  label: string;
}

/** Küpe numarası (ya da ad) ile hayvan arama (en az 2 karakter). */
export function AnimalSearchSelect({
  value,
  onChange,
  width = 240,
}: {
  value: AnimalChoice | null;
  onChange: (a: AnimalChoice | null) => void;
  width?: number;
}) {
  const [text, setText] = useState('');
  const search = useDebounced(text.trim());
  const enabled = search.length >= 2;
  const { data, isFetching } = useListVetAnimals({ search, pageSize: 20 }, { query: { enabled } });
  return (
    <Select
      showSearch={{ filterOption: false, onSearch: setText }}
      allowClear
      style={{ width }}
      placeholder="Küpe no ile hayvan"
      aria-label="Hayvan"
      value={value ? value.id : undefined}
      labelRender={() => value?.label}
      loading={enabled && isFetching}
      options={
        enabled
          ? (data?.data.items ?? []).map((a) => ({
              value: a.id,
              label: a.name ? `${a.earTag} · ${a.name}` : a.earTag,
            }))
          : []
      }
      notFoundContent={enabled ? 'Hayvan bulunamadı' : 'Aramak için en az 2 karakter yazın'}
      onChange={(id: string | undefined, option) => {
        const label = Array.isArray(option) ? '' : String(option?.label ?? '');
        onChange(id ? { id, label } : null);
      }}
    />
  );
}
