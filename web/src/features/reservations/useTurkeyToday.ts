import { useEffect, useState } from 'react';
import { turkeyToday } from '../../lib/turkeyTime';

/**
 * Türkiye'de bugünün tarihi; sayfa gece yarısından sonra açık kalırsa kendiliğinden güncellenir
 * (dakikada bir ve sekme yeniden görünür olunca denetlenir).
 */
export function useTurkeyToday(): string {
  const [today, setToday] = useState(() => turkeyToday());
  useEffect(() => {
    const check = () => setToday(turkeyToday());
    const id = window.setInterval(check, 30_000);
    document.addEventListener('visibilitychange', check);
    return () => {
      window.clearInterval(id);
      document.removeEventListener('visibilitychange', check);
    };
  }, []);
  return today;
}
