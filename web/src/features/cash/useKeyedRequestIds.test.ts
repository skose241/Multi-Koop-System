import { renderHook } from '@testing-library/react';
import { useKeyedRequestIds } from './useKeyedRequestIds';

describe('useKeyedRequestIds', () => {
  it('aynı anahtar için kimlik sabit kalır (pencere kapanıp açılsa da), renew ile yenilenir', () => {
    const { result, rerender } = renderHook(() => useKeyedRequestIds());
    const first = result.current.get('pay:a-1');
    rerender();
    expect(result.current.get('pay:a-1')).toBe(first);
    expect(result.current.get('pay:a-2')).not.toBe(first);
    result.current.renew('pay:a-1');
    expect(result.current.get('pay:a-1')).not.toBe(first);
  });
});
