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
import { endSession, persistTokens, refreshSession, waitForRefresh } from '../api/client';
import { ApiError, STORAGE_ERROR_CODE } from '../api/errors';
import { logout } from '../api/generated/endpoints/giriş/giriş';
import { getMe } from '../api/generated/endpoints/kimlik-ve-yetki/kimlik-ve-yetki';
import type { AuthTokensDto, MeDto } from '../api/generated/model';
import { accessTokenStore, sessionEpoch, setSessionExpiredHandler } from '../api/session';
import { tokenStorage } from '../api/tokenStorage';
import { SessionStorageError } from '../features/auth/authErrors';

type Status = 'loading' | 'authenticated' | 'anonymous' | 'unavailable';

/** "Bağlantı yok" ekranının nedeni: ağ, sunucu hatası ya da telefonun güvenli deposu. */
export type UnavailableReason = 'network' | 'server' | 'storage';

export function classifyUnavailable(error: unknown): UnavailableReason {
  if (error instanceof ApiError) {
    if (error.isNetworkError) return 'network';
    if (error.code === STORAGE_ERROR_CODE) return 'storage';
  }
  return 'server';
}

const EXPIRED_NOTICE = 'Oturumunuzun süresi doldu. Lütfen yeniden giriş yapın.';

export interface AuthContextValue {
  status: Status;
  me: MeDto | null;
  unavailableReason: UnavailableReason;
  /** Sunucudan gelen izinlere bakar (rol adına değil). */
  hasPermission: (permission: string) => boolean;
  /** Oturum yerelde bittiğinde giriş ekranında gösterilen bilgi (süre doldu, PIN değişti vb.). */
  loginNotice: string | null;
  /** Giriş/OTP sonrası: belirteçleri güvenli depoya yazar, kullanıcı bilgisini çeker. Öncekinin önbelleği silinir. */
  signIn: (tokens: AuthTokensDto) => Promise<void>;
  /**
   * PIN değişimi sonrası yeni belirteçleri saklar (kullanıcı aynıdır; önbellek korunur). `epoch` değişim BAŞLARKEN
   * alınan oturum sayacıdır: yanıt gelene kadar çıkış/başka giriş olduysa hiçbir şey yazılmaz ve false döner.
   */
  replaceTokens: (tokens: AuthTokensDto, epoch: number) => Promise<boolean>;
  /**
   * Çıkış: uçuştaki refresh beklenir, sunucuda EN GÜNCEL belirteçle oturum + cihaz tanıması iptal edilir, sonra yerel
   * belirteçler ve önbellek silinir. Sunucuya ulaşılamazsa ya da depo okunamazsa oturum korunur ve false döner.
   * `force`: beklemeden yalnızca yerel temizlik yapar (`notice` giriş ekranında gösterilir).
   */
  signOut: (options?: { force?: boolean; notice?: string }) => Promise<boolean>;
  /** Geçici hata sonrası oturum geri alımını yeniden dener. */
  retryBootstrap: () => void;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [status, setStatus] = useState<Status>('loading');
  const [me, setMe] = useState<MeDto | null>(null);
  const [loginNotice, setLoginNotice] = useState<string | null>(null);
  const [unavailableReason, setUnavailableReason] = useState<UnavailableReason>('network');
  const [attempt, setAttempt] = useState(0);

  const reset = useCallback(
    (notice: string | null) => {
      accessTokenStore.set(null);
      setMe(null);
      setLoginNotice(notice);
      setStatus('anonymous');
      queryClient.clear();
    },
    [queryClient],
  );

  const markUnavailable = useCallback((error: unknown) => {
    setUnavailableReason(classifyUnavailable(error));
    setStatus('unavailable');
  }, []);

  /** Kullanıcı bilgisini çeker; yanıt geldiğinde oturum değiştiyse (çıkış/başka kullanıcı) sonucu yok sayar. */
  const loadMe = useCallback(
    async (epoch: number) => {
      try {
        const response = await getMe();
        if (sessionEpoch.get() !== epoch) return;
        setMe(response.data);
        setStatus('authenticated');
      } catch (e) {
        if (sessionEpoch.get() !== epoch) return;
        // 401 ise istemci oturumu zaten bitirdi (reset); diğer hatalarda bağlantı sorunu gösterilir.
        if (!(e instanceof ApiError && e.status === 401)) markUnavailable(e);
      }
    },
    [markUnavailable],
  );

  // Uygulama açılışında saklı refresh belirteciyle oturum geri alınır.
  // Yalnızca 401/403'te anonim olunur; geçici hatada belirteçler korunur ve "bağlantı yok" gösterilir.
  useEffect(() => {
    let cancelled = false;
    const epoch = sessionEpoch.get();
    (async () => {
      const result = await refreshSession(epoch);
      if (cancelled || result.kind === 'stale') return;
      if (result.kind === 'invalid') {
        if (endSession(epoch, false)) reset(null);
        return;
      }
      if (result.kind === 'error') return markUnavailable(result.error);
      await loadMe(epoch);
    })();
    return () => {
      cancelled = true;
    };
  }, [loadMe, reset, markUnavailable, attempt]);

  const retryBootstrap = useCallback(() => {
    setStatus('loading');
    setAttempt((n) => n + 1);
  }, []);

  useEffect(() => {
    setSessionExpiredHandler(() => reset(EXPIRED_NOTICE));
    return () => setSessionExpiredHandler(null);
  }, [reset]);

  const store = useCallback(async (tokens: AuthTokensDto, epoch?: number) => {
    try {
      return await persistTokens(tokens, epoch);
    } catch {
      throw new SessionStorageError();
    }
  }, []);

  const signIn = useCallback(
    async (tokens: AuthTokensDto) => {
      // Yeni oturum: uçuştaki eski refresh/istek/getMe sonuçları artık uygulanmaz.
      const epoch = sessionEpoch.bump();
      queryClient.clear();
      setMe(null);
      if (!(await store(tokens, epoch))) return;
      setLoginNotice(null);
      await loadMe(epoch);
    },
    [loadMe, queryClient, store],
  );

  const replaceTokens = useCallback(
    (tokens: AuthTokensDto, epoch: number) => store(tokens, epoch),
    [store],
  );

  const signOut = useCallback(
    async (options?: { force?: boolean; notice?: string }) => {
      if (!options?.force) {
        // Uçuştaki refresh bitsin: logout, dönen EN GÜNCEL belirteçle gönderilir (sunucu yarışı da kapanır).
        await waitForRefresh();
        let refreshToken: string | null;
        try {
          refreshToken = await tokenStorage.getRefreshReliable();
        } catch {
          return false; // depo okunamadı: "başarılı çıkış" sayılmaz, kullanıcı zorla çıkabilir
        }
        if (refreshToken) {
          try {
            await logout({ refreshToken });
          } catch (e) {
            // 401: oturum zaten bitmiş. Başka hata: sunucuda oturum açık kalmış olabilir; oturum korunur.
            if (!(e instanceof ApiError && e.status === 401)) return false;
          }
        }
      }
      // Önce sayaç: bundan sonra gelen hiçbir eski yanıt belirteç yazamaz/oturum bitiremez.
      sessionEpoch.bump();
      accessTokenStore.set(null);
      const cleared = tokenStorage.clearAll().catch(() => undefined);
      // Ekran depoyu beklemez: depo yanıt vermese de kullanıcı çıkabilir (silme sırada kalır).
      reset(options?.notice ?? null);
      await cleared;
      return true;
    },
    [reset],
  );

  const value = useMemo<AuthContextValue>(
    () => ({
      status,
      me,
      unavailableReason,
      hasPermission: (p: string) => me?.permissions.includes(p) ?? false,
      loginNotice,
      signIn,
      replaceTokens,
      signOut,
      retryBootstrap,
    }),
    [status, me, unavailableReason, loginNotice, signIn, replaceTokens, signOut, retryBootstrap],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth, AuthProvider içinde kullanılmalı.');
  return ctx;
}
