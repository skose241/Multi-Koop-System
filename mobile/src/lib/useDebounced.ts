import { useEffect, useState } from 'react';

/** Değer, `ms` süre değişmeden kalınca güncellenir (arama kutuları için). */
export function useDebounced<T>(value: T, ms = 350): T {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), ms);
    return () => clearTimeout(timer);
  }, [value, ms]);
  return debounced;
}
