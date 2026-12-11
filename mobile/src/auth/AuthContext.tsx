import { useQueryClient } from '@tanstack/react-query';
import NetInfo from '@react-native-community/netinfo';
import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import { AppState } from 'react-native';
import { endSession, persistTokens, refreshSession, waitForRefresh } from '../api/client';
import { ApiError, STORAGE_ERROR_CODE } from '../api/errors';
import { logout } from '../api/generated/endpoints/giriş/giriş';
import { getMe } from '../api/generated/endpoints/kimlik-ve-yetki/kimlik-ve-yetki';
import type { AuthTokensDto, MeDto } from '../api/generated/model';
import {
  accessTokenStore,
  sessionEpoch,
  setSessionExpiredHandler,
  verifiedUser,
} from '../api/session';
import { tokenStorage } from '../api/tokenStorage';
import { SessionStorageError } from '../features/auth/authErrors';
import { OFFLINE_RECONNECT_MS } from '../offline/limits';
import { getOfflineStore } from '../offline/store';
import type { OfflineProfile } from '../offline/types';
import { registerPush } from '../push/register';

/** `offline`: ağ yokken, daha önce giriş yapmış toplayıcı için yalnızca süt toplama ekranları açık. */
type Status = 'loading' | 'authenticated' | 'anonymous' | 'unavailable' | 'offline';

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
const KEPT_RECORDS_NOTICE = ' Telefondaki kayıtlarınız silinmedi; giriş yapınca gönderilecek.';
export const MILK_CREATE_PERMISSION = 'Milk.Record.Create';
/** Bağlantı gelince normal moda geçişin, açık bir forma yer bırakmak için bekleme süresi. */
const RELEASE_DELAY_MS = 400;
/** Girişte önceki kullanıcının yerel verisinin silinmesi için en çok beklenecek süre. */
const CLEAR_WAIT_MS = 3000;

export interface AuthContextValue {
  status: Status;
  me: MeDto | null;
  unavailableReason: UnavailableReason;
  /** İnternetsiz toplama modunda: telefonda saklı profil (yalnızca kimlik, ad). */
  offlineProfile: OfflineProfile | null;
  /** Sunucunun kimliğini doğruladığı kullanıcı (internetsiz modda bağlantı gelene kadar null). */
  verifiedUserId: string | null;
  /** İnternetsiz moddayken bağlantı geldi ve normal moda geçiş, açık forma yer bırakmak için bekliyor. */
  onlineReady: boolean;
  /**
   * İnternetsiz modda ekranın açık bir formu varsa çağrılır; bırakılana kadar normal moda geçilmez (yazılmakta olan değer
   * kaybolmaz). Dönen işlev bırakır.
   */
  holdOffline: () => () => void;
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
   * Telefondaki GÖNDERİLMEMİŞ süt kayıtları silinmez; yalnızca hane listesi (paket) ve çevrimdışı profil silinir.
   */
  signOut: (options?: { force?: boolean; notice?: string }) => Promise<boolean>;
  /** Geçici hata sonrası oturum geri alımını yeniden dener. */
  retryBootstrap: () => void;
}

const AuthContext = createContext<AuthContextValue | null>(null);

/** Paket ve çevrimdışı profil silinir; kuyruk (gönderilmemiş kayıtlar) KORUNUR. Hata sessizdir. */
async function clearOfflineSession(): Promise<void> {
  try {
    await (await getOfflineStore()).clearSessionData();
  } catch {
    // yerel veritabanı açılamadıysa yapılacak bir şey yok
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [status, setStatusState] = useState<Status>('loading');
  const [me, setMe] = useState<MeDto | null>(null);
  const [loginNotice, setLoginNotice] = useState<string | null>(null);
  const [unavailableReason, setUnavailableReason] = useState<UnavailableReason>('network');
  const [attempt, setAttempt] = useState(0);
  const [offlineProfile, setOfflineProfile] = useState<OfflineProfile | null>(null);
  const [verifiedUserId, setVerifiedUserId] = useState<string | null>(null);
  const [onlineReady, setOnlineReady] = useState(false);

  const statusRef = useRef<Status>('loading');
  const holdsRef = useRef(0);
  const pendingMeRef = useRef<MeDto | null>(null);
  const releaseTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const reconnecting = useRef(false);
  const clearing = useRef<Promise<void>>(Promise.resolve());

  const setStatus = useCallback((s: Status) => {
    statusRef.current = s;
    setStatusState(s);
  }, []);

  const reset = useCallback(
    (notice: string | null) => {
      const wasOffline = statusRef.current === 'offline';
      accessTokenStore.set(null);
      verifiedUser.set(null);
      pendingMeRef.current = null;
      setOnlineReady(false);
      setVerifiedUserId(null);
      setOfflineProfile(null);
      setMe(null);
      setLoginNotice(notice);
      setStatus('anonymous');
      queryClient.clear();
      // Oturum bitti (çıkış, 401/403): hane listesi ve profil silinir; gönderilmemiş kayıtlar KALIR.
      clearing.current = (async () => {
        let kept = 0;
        if (wasOffline && notice) {
          try {
            const c = await (await getOfflineStore()).countUnsent();
            kept = c.pending + c.problem;
          } catch {
            kept = 0;
          }
        }
        await clearOfflineSession();
        // İnternetsiz moddan atıldıysa: kayıtların telefonda durduğu söylenir (yalnızca hâlâ giriş ekranındaysak).
        if (kept > 0 && statusRef.current === 'anonymous')
          setLoginNotice(notice + KEPT_RECORDS_NOTICE);
      })();
    },
    [queryClient, setStatus],
  );

  const markUnavailable = useCallback(
    (error: unknown) => {
      setUnavailableReason(classifyUnavailable(error));
      setStatus('unavailable');
    },
    [setStatus],
  );

  /**
   * Açılışta ağ/sunucu hatası: daha önce bu telefonda giriş yapmış ve süt kaydı izni olan kullanıcı için
   * internetsiz toplama moduna geçilir. Saklı refresh belirteci olduğu için buraya gelinmiştir (belirteç yoksa `invalid`
   * döner). Güvenli depo hatasında geçilmez.
   */
  const tryOffline = useCallback(
    async (error: unknown, epoch: number): Promise<boolean> => {
      if (classifyUnavailable(error) === 'storage') return false;
      let profile: OfflineProfile | null;
      try {
        profile = await (await getOfflineStore()).getProfile();
      } catch {
        return false;
      }
      if (!profile || sessionEpoch.get() !== epoch) return false;
      setOfflineProfile(profile);
      setStatus('offline');
      return true;
    },
    [setStatus],
  );

  /** Profil, doğrulanmış kullanıcı için yazılır; izin kalktıysa silinir. Oturum bu arada bittiyse yazılmaz. */
  const syncProfile = useCallback(async (user: MeDto, epoch: number) => {
    try {
      const repo = await getOfflineStore();
      if (sessionEpoch.get() !== epoch) return;
      if (user.permissions.includes(MILK_CREATE_PERMISSION)) {
        await repo.saveProfile(user.userId, user.fullName, new Date().toISOString());
      } else {
        await repo.clearSessionData();
      }
    } catch {
      // yerel veritabanı yoksa yalnızca internetsiz mod kullanılamaz
    }
  }, []);

  /** Doğrulanmış kullanıcıyı uygular. İnternetsiz modda açık form varsa görünür geçiş bırakılana kadar bekler. */
  const applyMe = useCallback(
    (user: MeDto) => {
      if (statusRef.current === 'offline' && holdsRef.current > 0) {
        pendingMeRef.current = user;
        setOnlineReady(true);
        return;
      }
      pendingMeRef.current = null;
      setOnlineReady(false);
      setOfflineProfile(null);
      setMe(user);
      setStatus('authenticated');
    },
    [setStatus],
  );

  /** Kullanıcı bilgisini çeker; yanıt geldiğinde oturum değiştiyse (çıkış/başka kullanıcı) sonucu yok sayar. */
  const loadMe = useCallback(
    async (epoch: number, mode: 'signin' | 'bootstrap' | 'reconnect' = 'signin') => {
      try {
        const response = await getMe();
        if (sessionEpoch.get() !== epoch) return;
        verifiedUser.set({ userId: response.data.userId, epoch });
        setVerifiedUserId(response.data.userId);
        void syncProfile(response.data, epoch);
        applyMe(response.data);
      } catch (e) {
        if (sessionEpoch.get() !== epoch) return;
        // 401 ise istemci oturumu zaten bitirdi (reset); diğer hatalarda bağlantı sorunu gösterilir.
        if (e instanceof ApiError && e.status === 401) return;
        if (mode === 'reconnect') {
          if (e instanceof ApiError && e.status === 403 && endSession(epoch, false)) {
            reset(EXPIRED_NOTICE);
          }
          return; // diğer hatalarda internetsiz modda kal
        }
        if (mode === 'bootstrap' && (await tryOffline(e, epoch))) return;
        if (sessionEpoch.get() === epoch) markUnavailable(e);
      }
    },
    [applyMe, markUnavailable, reset, syncProfile, tryOffline],
  );

  // Uygulama açılışında saklı refresh belirteciyle oturum geri alınır.
  // Yalnızca 401/403'te anonim olunur; geçici hatada belirteçler korunur ve "bağlantı yok" (ya da, süt toplama izni olan
  // bir kullanıcı için, internetsiz toplama modu) gösterilir.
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
      if (result.kind === 'error') {
        if (await tryOffline(result.error, epoch)) return;
        if (!cancelled && sessionEpoch.get() === epoch) markUnavailable(result.error);
        return;
      }
      await loadMe(epoch, 'bootstrap');
    })();
    return () => {
      cancelled = true;
    };
  }, [loadMe, reset, markUnavailable, tryOffline, attempt]);

  const retryBootstrap = useCallback(() => {
    setStatus('loading');
    setAttempt((n) => n + 1);
  }, [setStatus]);

  /** İnternetsiz moddayken sessizce oturumu yenilemeyi dener (ekran değişmez). */
  const reconnect = useCallback(async () => {
    if (reconnecting.current || statusRef.current !== 'offline' || pendingMeRef.current) return;
    reconnecting.current = true;
    const epoch = sessionEpoch.get();
    try {
      const result = await refreshSession(epoch);
      if (result.kind === 'stale' || sessionEpoch.get() !== epoch) return;
      if (result.kind === 'invalid') {
        // Sunucu oturumu reddetti (401/403): sessizce değil, nedeniyle söylenir.
        if (endSession(epoch, false)) reset(EXPIRED_NOTICE);
        return;
      }
      if (result.kind === 'error') return;
      await loadMe(epoch, 'reconnect');
    } finally {
      reconnecting.current = false;
    }
  }, [loadMe, reset]);

  useEffect(() => {
    if (status !== 'offline') return;
    const timer = setInterval(() => void reconnect(), OFFLINE_RECONNECT_MS);
    const appSub = AppState.addEventListener('change', (s) => {
      if (s === 'active') void reconnect();
    });
    const netSub = NetInfo.addEventListener((state) => {
      if (state?.isConnected !== false) void reconnect();
    });
    return () => {
      clearInterval(timer);
      appSub.remove();
      netSub?.();
    };
  }, [status, reconnect]);

  const holdOffline = useCallback(() => {
    holdsRef.current += 1;
    let released = false;
    return () => {
      if (released) return;
      released = true;
      holdsRef.current -= 1;
      if (holdsRef.current > 0) return;
      // Hemen değil: yeni ekran (ör. "sıradaki hane") kendi tutuşunu alabilsin.
      if (releaseTimer.current) clearTimeout(releaseTimer.current);
      releaseTimer.current = setTimeout(() => {
        releaseTimer.current = null;
        const pending = pendingMeRef.current;
        if (holdsRef.current === 0 && pending && statusRef.current === 'offline') applyMe(pending);
      }, RELEASE_DELAY_MS);
    };
  }, [applyMe]);

  useEffect(
    () => () => {
      if (releaseTimer.current) clearTimeout(releaseTimer.current);
    },
    [],
  );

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
      verifiedUser.set(null);
      queryClient.clear();
      setMe(null);
      setVerifiedUserId(null);
      // Önceki kullanıcıdan kalan hane listesi/profil yeni oturuma geçmesin (kuyruğa dokunulmaz); yeni profil, kimlik
      // doğrulanınca (getMe) yazılır.
      // Silme BİTMEDEN yeni belirteç yazılmaz (kısa zaman aşımıyla: veritabanı takılırsa giriş engellenmez).
      // Bekleme dolduysa geç kalan silme artık başlatılmaz: yeni kullanıcının profilini/paketini silerdi.
      let waiting = true;
      let waitTimer: ReturnType<typeof setTimeout> | undefined;
      await Promise.race([
        clearing.current.then(() => (waiting ? clearOfflineSession() : undefined)),
        new Promise<void>((resolve) => {
          waitTimer = setTimeout(resolve, CLEAR_WAIT_MS);
        }),
      ]);
      waiting = false;
      clearTimeout(waitTimer);
      if (!(await store(tokens, epoch))) return;
      setLoginNotice(null);
      await loadMe(epoch);
    },
    [loadMe, queryClient, store],
  );

  const replaceTokens = useCallback(
    async (tokens: AuthTokensDto, epoch: number) => {
      const stored = await store(tokens, epoch);
      // PIN değişince sunucu yeni cihaz belirteci verir; push kaydı eskisine bağlıydı.
      if (stored) void registerPush({ ask: false });
      return stored;
    },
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
      await clearing.current;
      return true;
    },
    [reset],
  );

  const value = useMemo<AuthContextValue>(
    () => ({
      status,
      me,
      unavailableReason,
      offlineProfile,
      verifiedUserId,
      onlineReady,
      holdOffline,
      hasPermission: (p: string) =>
        status === 'offline'
          ? p === MILK_CREATE_PERMISSION
          : (me?.permissions.includes(p) ?? false),
      loginNotice,
      signIn,
      replaceTokens,
      signOut,
      retryBootstrap,
    }),
    [
      status,
      me,
      unavailableReason,
      offlineProfile,
      verifiedUserId,
      onlineReady,
      holdOffline,
      loginNotice,
      signIn,
      replaceTokens,
      signOut,
      retryBootstrap,
    ],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth, AuthProvider içinde kullanılmalı.');
  return ctx;
}
