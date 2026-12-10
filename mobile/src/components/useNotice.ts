import { useCallback, useState } from 'react';

/**
 * Hata/bilgi mesajı durumu. Her yeni (boş olmayan) mesajda `tick` artar; `Screen` buna bakıp en üste kaydırır,
 * böylece klavye açıkken de ve aynı hata art arda gelse de mesaj görünür.
 */
export function useNotice<T>() {
  const [state, setState] = useState<{ value: T | null; tick: number }>({ value: null, tick: 0 });
  const set = useCallback(
    (value: T | null) => setState((s) => ({ value, tick: value === null ? s.tick : s.tick + 1 })),
    [],
  );
  return [state.value, set, state.tick] as const;
}
