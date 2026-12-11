import { act, renderHook } from '@testing-library/react-native';
import { AppState } from 'react-native';
import { msUntilTurkeyMidnight } from './turkeyTime';
import { useTurkeyToday } from './useTurkeyToday';

afterEach(() => {
  jest.useRealTimers();
  jest.restoreAllMocks();
});

describe('Türkiye gece yarısı', () => {
  it('gece yarısına kalan süre', async () => {
    expect(msUntilTurkeyMidnight(new Date('2026-12-10T20:59:30Z'))).toBe(30_000);
    expect(msUntilTurkeyMidnight(new Date('2026-12-10T21:00:00Z'))).toBe(24 * 60 * 60 * 1000);
  });
});

describe('useTurkeyToday', () => {
  it('uygulama açıkken gece yarısı geçince "bugün" kendiliğinden güncellenir', async () => {
    jest.useFakeTimers({ now: new Date('2026-12-10T20:59:30Z') });
    const { result } = await renderHook(() => useTurkeyToday());
    expect(result.current).toBe('2026-12-10');
    await act(async () => {
      jest.advanceTimersByTime(29_000);
    });
    expect(result.current).toBe('2026-12-10');
    await act(async () => {
      jest.advanceTimersByTime(2_000); // 21:00:01 UTC = 00:00:01 Türkiye
    });
    expect(result.current).toBe('2026-12-11');
  });

  it('yıl sonu geçişi ve ay değişimi', async () => {
    jest.useFakeTimers({ now: new Date('2026-12-31T20:59:59Z') });
    const { result } = await renderHook(() => useTurkeyToday());
    await act(async () => {
      jest.advanceTimersByTime(2_000);
    });
    expect(result.current).toBe('2027-01-01');
  });

  it('uygulama öne gelince kontrol eder (zamanlayıcı arka planda durmuş olabilir)', async () => {
    jest.useFakeTimers({ now: new Date('2026-12-10T10:00:00Z') });
    let handler: ((s: string) => void) | undefined;
    jest.spyOn(AppState, 'addEventListener').mockImplementation(((
      _e: string,
      h: (s: string) => void,
    ) => {
      handler = h;
      return { remove: jest.fn() };
    }) as never);
    const { result } = await renderHook(() => useTurkeyToday());
    expect(result.current).toBe('2026-12-10');
    jest.setSystemTime(new Date('2026-12-12T05:00:00Z')); // zamanlayıcı çalışmadan iki gün geçti
    await act(async () => handler?.('active'));
    expect(result.current).toBe('2026-12-12');
  });

  it('kapanışta zamanlayıcıyı ve AppState aboneliğini temizler', async () => {
    jest.useFakeTimers({ now: new Date('2026-12-10T10:00:00Z') });
    const remove = jest.fn();
    jest.spyOn(AppState, 'addEventListener').mockReturnValue({ remove } as never);
    const { unmount } = await renderHook(() => useTurkeyToday());
    const clear = jest.spyOn(globalThis, 'clearTimeout');
    await unmount();
    expect(remove).toHaveBeenCalledTimes(1);
    expect(clear).toHaveBeenCalled(); // bekleyen gece yarısı zamanlayıcısı iptal edildi
  });
});
