import { useEffect, useState } from 'react';

/** Değeri `delay` ms sonra günceller (arama kutularında her tuşta istek atılmasın). */
export function useDebounced<T>(value: T, delay = 300): T {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delay);
    return () => clearTimeout(timer);
  }, [value, delay]);
  return debounced;
}
