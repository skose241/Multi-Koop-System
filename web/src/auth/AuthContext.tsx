import { useQueryClient } from '@tanstack/react-query';
import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from 'react';
import { refreshSession } from '../api/client';
import { ApiError } from '../api/errors';
import { getMe } from '../api/generated/endpoints/kimlik-ve-yetki/kimlik-ve-yetki';
import { logout } from '../api/generated/endpoints/giriş/giriş';
import type { AuthTokensDto, MeDto } from '../api/generated/model';
import { accessTokenStore, setSessionExpiredHandler } from '../api/session';

type Status = 'loading' | 'authenticated' | 'anonymous' | 'unavailable';

export interface AuthContextValue {
  status: Status;
  me: MeDto | null;
  /** Rol adına değil izne bakar. */
  hasPermission: (permission: string) => boolean;
  hasAnyPermission: (permissions: readonly string[]) => boolean;
  /** Giriş/OTP/PIN değişimi sonrası: token'ı belleğe alır, izinleri sunucudan çeker. */
  signIn: (tokens: AuthTokensDto) => Promise<void>;
  /** Çıkış: sunucuda refresh çerezini iptal eder. Sunucuya ulaşılamazsa oturum korunur ve false döner. */
  signOut: () => Promise<boolean>;
  /** Sayfa yenilemede geçici hata olduysa oturum geri alımını yeniden dener. */
  retryBootstrap: () => void;
  /** İzinler değişmiş olabilir (rol düzenlemesi sonrası) */
  refreshMe: () => Promise<void>;
}

const ME_REFRESH_MIN_MS = 60_000;

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [status, setStatus] = useState<Status>('loading');
  const [me, setMe] = useState<MeDto | null>(null);

  const reset = useCallback(() => {
    accessTokenStore.set(null);
    setMe(null);
    setStatus('anonymous');
    queryClient.clear();
  }, [queryClient]);

  const loadMe = useCallback(async () => {
    const response = await getMe();
    setMe(response.data);
    setStatus('authenticated');
  }, []);

  const [bootstrapAttempt, setBootstrapAttempt] = useState(0);

  // Sayfa yenilenince access token kaybolur; çerezdeki refresh ile oturum geri alınır.
  // Yalnızca 401/403'te anonim olunur; geçici hatada "bağlantı sorunu" durumu gösterilir.
  useEffect(() => {
    let cancelled = false;
    (async () => {
      const result = await refreshSession();
      if (cancelled) return;
      if (result.kind === 'invalid') return reset();
      if (result.kind === 'error') return setStatus('unavailable');
      try {
        await loadMe();
      } catch (e) {
        // 401 ise istemci oturumu zaten bitirdi (reset); diğer hatalarda bağlantı sorunu gösterilir.
        if (!cancelled && !(e instanceof ApiError && e.status === 401)) setStatus('unavailable');
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [loadMe, reset, bootstrapAttempt]);

  const retryBootstrap = useCallback(() => {
    setStatus('loading');
    setBootstrapAttempt((n) => n + 1);
  }, []);

  useEffect(() => {
    setSessionExpiredHandler(reset);
    return () => setSessionExpiredHandler(null);
  }, [reset]);

  const signIn = useCallback(
    async (tokens: AuthTokensDto) => {
      queryClient.clear();
      accessTokenStore.set(tokens.accessToken);
      await loadMe();
    },
    [loadMe, queryClient],
  );

  const signOut = useCallback(async () => {
    try {
      await logout();
    } catch (e) {
      // Oturum zaten bittiyse (401) istemci temizlenmiştir; başka hatada çerez sunucuda duruyor olabilir:
      // oturum korunur, çağıran uyarı gösterir.
      if (e instanceof ApiError && e.status === 401) return true;
      return false;
    }
    reset();
    return true;
  }, [reset]);

  const refreshMe = useCallback(async () => {
    try {
      await loadMe();
    } catch {
      // 401 ise istemci zaten oturumu bitirir; diğer hatalarda mevcut izinler korunur.
    }
  }, [loadMe]);

  // İzinler değişmiş olabilir: pencereye dönülünce ve düzenli aralıkla /api/me yenilenir.
  useEffect(() => {
    if (status !== 'authenticated') return;
    let last = Date.now();
    const refreshIfStale = () => {
      if (Date.now() - last < ME_REFRESH_MIN_MS) return;
      last = Date.now();
      void refreshMe();
    };
    const onVisible = () => document.visibilityState === 'visible' && refreshIfStale();
    window.addEventListener('focus', refreshIfStale);
    document.addEventListener('visibilitychange', onVisible);
    const timer = setInterval(refreshIfStale, ME_REFRESH_MIN_MS);
    return () => {
      window.removeEventListener('focus', refreshIfStale);
      document.removeEventListener('visibilitychange', onVisible);
      clearInterval(timer);
    };
  }, [status, refreshMe]);

  const value = useMemo<AuthContextValue>(() => {
    const perms = new Set(me?.permissions ?? []);
    return {
      status,
      me,
      hasPermission: (p) => perms.has(p),
      hasAnyPermission: (list) => list.some((p) => perms.has(p)),
      signIn,
      signOut,
      retryBootstrap,
      refreshMe,
    };
  }, [status, me, signIn, signOut, retryBootstrap, refreshMe]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth, AuthProvider içinde kullanılmalı.');
  return ctx;
}
