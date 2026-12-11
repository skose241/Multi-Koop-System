import { useEffect, useState } from 'react';
import { AppState } from 'react-native';
import { msUntilTurkeyMidnight, turkeyToday } from './turkeyTime';

/** Zamanlayıcı tek seferde en çok bu kadar uyur (uzun zamanlayıcılar arka planda güvenilmez; her uyanışta yeniden hesaplanır). */
const MAX_SLEEP_MS = 5 * 60 * 1000;

/**
 * Türkiye'de "bugün" (`YYYY-MM-DD`). Uygulama açıkken Türkiye gece yarısı geçince ve uygulama öne gelince
 * güncellenir; böylece "bugünkü süt" gibi ekranlar eski günde takılı kalmaz.
 */
export function useTurkeyToday(): string {
  const [today, setToday] = useState(() => turkeyToday());
  useEffect(() => {
    let timer: ReturnType<typeof setTimeout> | undefined;
    const schedule = () => {
      if (timer) clearTimeout(timer);
      timer = setTimeout(
        () => {
          setToday(turkeyToday());
          schedule();
        },
        Math.min(msUntilTurkeyMidnight() + 500, MAX_SLEEP_MS),
      );
    };
    schedule();
    const sub = AppState.addEventListener('change', (state) => {
      if (state === 'active') {
        setToday(turkeyToday());
        schedule();
      }
    });
    return () => {
      if (timer) clearTimeout(timer);
      sub.remove();
    };
  }, []);
  return today;
}
