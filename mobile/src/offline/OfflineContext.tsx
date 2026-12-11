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
import {
  getMilkCollectorPackage,
  recordMilkBatch,
} from '../api/generated/endpoints/süt-takip/süt-takip';
import { sessionEpoch, verifiedUser } from '../api/session';
import { MILK_CREATE_PERMISSION, useAuth } from '../auth/AuthContext';
import { daysBetween, msUntilTurkeyMidnight } from '../lib/turkeyTime';
import { cellOf } from './collectModel';
import { clockIssue, correctedNow, correctedToday, isDayAllowed, type ClockIssue } from './clock';
import { PACKAGE_REFRESH_MIN_MS } from './limits';
import { toPackageData } from './packageMapper';
import { lastSyncKey, type OfflineRepo } from './repo';
import { getOfflineStore } from './store';
import { SyncEngine, type RoundSummary } from './syncEngine';
import type { PackageData, PkgHousehold, QueueRow, Session, Source } from './types';
import { newClientId } from './uuid';

export type SaveResult =
  | { kind: 'saved'; row: QueueRow }
  /** Bu hane/gün/sağım için telefonda zaten kayıt var (çift dokunuş dahil). */
  | { kind: 'duplicate' }
  /** Sunucudaki paketten bu hücre zaten dolu. */
  | { kind: 'filled' }
  | { kind: 'notAllowed' }
  | { kind: 'noPackage' }
  /** Yerel yazma başarısız: kayıt telefonda DEĞİL. */
  | { kind: 'dbError' };

export type EditResult = 'ok' | 'locked' | 'error';

export interface OfflineValue {
  userId: string | null;
  /** Yerel veritabanı açılamadı. */
  storeError: boolean;
  loaded: boolean;
  pkg: PackageData | null;
  queue: QueueRow[];
  lastSyncAt: string | null;
  syncing: boolean;
  /** Ağ var mı (NetInfo); bilinmiyorsa true. */
  online: boolean;
  /** Sunucu saatine göre düzeltilmiş "şimdi". */
  now: () => Date;
  /** Telefon saati şüpheli mi (sunucudan çok farklı ya da geri alınmış)? Şüpheliyken kayıt için tarih sorulur. */
  clockIssue: ClockIssue | null;
  /** Saati şimdi yeniden değerlendirir (kayıttan önce çağrılır). */
  checkClock: () => ClockIssue | null;
  /** Bu uygulama açılışında bu gün onaylandı mı / onayla. */
  isDateConfirmed: (date: string) => boolean;
  confirmDate: (date: string) => void;
  /**
   * Telefon tarihi yanlışken kullanıcı gerçek günü seçer: "bugün" o güne kaydırılır ve onaylanmış sayılır.
   * Yalnızca bu uygulama açılışında ve yeni paket (taze sunucu saati) inene kadar geçerlidir.
   */
  setTodayManually: (day: string) => void;
  /** Düzeltilmiş Türkiye günü; gece yarısı geçince ve uygulama öne gelince güncellenir. */
  today: string;
  saveEntry: (input: {
    household: PkgHousehold;
    date: string;
    session: Session;
    kg: string;
    source: Source;
    deviceReadingId: string | null;
    measuredAt?: string | null;
  }) => Promise<SaveResult>;
  editEntry: (
    clientId: string,
    v: { kg: string; source: Source; deviceReadingId: string | null; measuredAt?: string | null },
  ) => Promise<EditResult>;
  deleteEntry: (clientId: string) => Promise<EditResult>;
  dismissProblem: (clientId: string) => Promise<void>;
  retryProblem: (clientId: string) => Promise<void>;
  syncNow: () => Promise<RoundSummary>;
  /** Paketi indirir (en sık dakikada bir; `force` ile hemen). Başarısızsa eski paket kalır. */
  refreshPackage: (force?: boolean) => Promise<'ok' | 'failed' | 'skipped'>;
  reload: () => Promise<void>;
}

/** Ölçüm zamanı (cihazdan gelen ya da şimdi); gelecekte kalan/bozuk değer düzeltilmiş "şimdi"ye çekilir. */
function clampMeasuredAt(value: string | null | undefined, now: Date): string {
  const ms = value ? new Date(value).getTime() : Number.NaN;
  return Number.isFinite(ms) && ms <= now.getTime()
    ? new Date(ms).toISOString()
    : now.toISOString();
}

const clockSeenKey = (userId: string) => `clock_seen:${userId}`;

const OfflineContext = createContext<OfflineValue | null>(null);

export function OfflineProvider({ children }: { children: ReactNode }) {
  const auth = useAuth();
  const userId = auth.me?.userId ?? auth.offlineProfile?.userId ?? null;
  const userIdRef = useRef(userId);
  const loadedUser = useRef<string | null>(null);
  const canCollect = auth.hasPermission(MILK_CREATE_PERMISSION);
  const canCollectRef = useRef(canCollect);
  useEffect(() => {
    userIdRef.current = userId;
    canCollectRef.current = canCollect;
  }, [userId, canCollect]);

  const [repo, setRepo] = useState<OfflineRepo | null>(null);
  const repoRef = useRef<OfflineRepo | null>(null);
  const [storeError, setStoreError] = useState(false);
  const [loaded, setLoaded] = useState(false);
  const [pkg, setPkg] = useState<PackageData | null>(null);
  const [queue, setQueue] = useState<QueueRow[]>([]);
  const [lastSyncAt, setLastSyncAt] = useState<string | null>(null);
  const [syncing, setSyncing] = useState(false);
  const [online, setOnline] = useState(true);
  const offsetRef = useRef(0);
  const lastSeenRef = useRef<number | null>(null);
  const lastSeenSaved = useRef(0);
  const confirmedDays = useRef(new Set<string>());
  /** Kullanıcının seçtiği güne göre tam gün kaydırması (ms); paket inince sıfırlanır. */
  const manualShift = useRef(0);
  const [clockIssueState, setClockIssueState] = useState<ClockIssue | null>(null);
  const [today, setToday] = useState(() => correctedToday(0));
  const pkgRef = useRef<PackageData | null>(null);
  const queueRef = useRef<QueueRow[]>([]);
  const loadSeq = useRef(0);
  const engineRef = useRef<SyncEngine | null>(null);
  const lastPackageAt = useRef(0);
  const packageFlight = useRef<{
    key: string;
    promise: Promise<'ok' | 'failed' | 'skipped'>;
  } | null>(null);
  /** NetInfo: bağlantı KESİN yok (isConnected === false). Bilinmiyorsa false: gönderim denenir. */
  const disconnectedRef = useRef(false);
  const mounted = useRef(true);
  /** Her gönderim parçasından sonra artar: paket inerken kayıt gönderildiyse inen paket eski kalmıştır. */
  const sendSeq = useRef(0);
  /** Paket, eşitleme turu sürerken indi: indirme başındaki sayaç. Tur sonunda sayaç değiştiyse paket yenilenir. */
  const packageSeq = useRef<number | null>(null);
  const refreshPackageRef = useRef<(force?: boolean) => Promise<unknown>>(() => Promise.resolve());

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const now = useCallback(() => correctedNow(offsetRef.current), []);

  /** Saati değerlendirir; saat ileri gidiyorsa "en son görülen" kalıcı güncellenir (geri gidiş fark edilsin diye). */
  const checkClock = useCallback((): ClockIssue | null => {
    const phone = Date.now();
    const issue = clockIssue({ offsetMs: offsetRef.current, lastSeenMs: lastSeenRef.current });
    setClockIssueState(issue);
    const uid = userIdRef.current;
    if (!issue && uid && (lastSeenRef.current === null || phone > lastSeenRef.current)) {
      lastSeenRef.current = phone;
      if (phone - lastSeenSaved.current > 30_000) {
        lastSeenSaved.current = phone;
        void repoRef.current?.setMeta(clockSeenKey(uid), String(phone)).catch(() => undefined);
      }
    }
    return issue;
  }, []);
  const isDateConfirmed = useCallback((d: string) => confirmedDays.current.has(d), []);
  const confirmDate = useCallback((d: string) => void confirmedDays.current.add(d), []);

  const setTodayManually = useCallback((day: string) => {
    const shift = daysBetween(correctedToday(offsetRef.current), day) * 86_400_000;
    manualShift.current += shift;
    offsetRef.current += shift;
    confirmedDays.current.add(day);
    setToday(correctedToday(offsetRef.current));
  }, []);

  // ---- veritabanı ----
  useEffect(() => {
    let cancelled = false;
    getOfflineStore().then(
      (r) => {
        if (cancelled) return;
        repoRef.current = r;
        setRepo(r);
        setStoreError(false);
      },
      () => {
        if (!cancelled) setStoreError(true);
      },
    );
    return () => {
      cancelled = true;
    };
  }, [auth.status]);

  const reload = useCallback(async () => {
    const r = repoRef.current;
    const uid = userIdRef.current;
    const seq = ++loadSeq.current;
    if (loadedUser.current !== uid) {
      // Kullanıcı değişti: öncekinin verisi bir an bile gösterilmez.
      loadedUser.current = uid;
      pkgRef.current = null;
      queueRef.current = [];
      if (mounted.current) {
        setPkg(null);
        setQueue([]);
        setLoaded(false);
      }
    }
    if (!r || !uid) {
      pkgRef.current = null;
      queueRef.current = [];
      if (mounted.current) {
        setPkg(null);
        setQueue([]);
        setLastSyncAt(null);
        setLoaded(true);
      }
      return;
    }
    try {
      const [p, q, last, seen] = await Promise.all([
        r.getPackage(uid),
        r.listQueue(uid),
        r.getMeta(lastSyncKey(uid)),
        r.getMeta(clockSeenKey(uid)),
      ]);
      if (seq !== loadSeq.current || !mounted.current || userIdRef.current !== uid) return;
      pkgRef.current = p;
      queueRef.current = q;
      if (p) offsetRef.current = p.clockOffsetMs + manualShift.current;
      if (seen !== null && Number.isFinite(Number(seen))) lastSeenRef.current = Number(seen);
      setPkg(p);
      setQueue(q);
      setLastSyncAt(last);
      setToday(correctedToday(offsetRef.current));
      setClockIssueState(
        clockIssue({ offsetMs: offsetRef.current, lastSeenMs: lastSeenRef.current }),
      );
      setLoaded(true);
    } catch {
      if (mounted.current) setStoreError(true);
    }
  }, []);

  useEffect(() => {
    void reload();
  }, [repo, userId, reload]);

  // ---- eşitleme motoru ----
  useEffect(() => {
    if (!repo) return;
    const engine = new SyncEngine({
      repo,
      send: async (request) => (await recordMilkBatch(request)).data as never,
      getSession: () => verifiedUser.get(),
      isOffline: () => disconnectedRef.current,
      isClockUnreliable: () =>
        manualShift.current !== 0 ||
        clockIssue({ offsetMs: offsetRef.current, lastSeenMs: lastSeenRef.current }) === 'rollback',
      now: () => correctedNow(offsetRef.current),
      onChange: () => {
        sendSeq.current += 1;
        void reload();
      },
      onRound: () => {
        void reload();
        const seq = packageSeq.current;
        packageSeq.current = null;
        if (seq !== null && seq !== sendSeq.current) void refreshPackageRef.current(true);
      },
    });
    engineRef.current = engine;
    return () => {
      engine.dispose();
      if (engineRef.current === engine) engineRef.current = null;
    };
  }, [repo, reload]);

  const syncNow = useCallback(async () => {
    const engine = engineRef.current;
    if (!engine) {
      return {
        noSession: true,
        requests: 0,
        sent: 0,
        conflicts: 0,
        problems: 0,
        transient: 0,
        missing: 0,
        network: false,
        server: false,
        auth: false,
        stale: false,
        dbError: false,
      } as RoundSummary;
    }
    if (mounted.current) setSyncing(true);
    try {
      return await engine.trigger();
    } finally {
      if (mounted.current && !engine.isRunning) setSyncing(false);
    }
  }, []);

  // ---- paket ----
  const refreshPackage = useCallback(
    (force = false): Promise<'ok' | 'failed' | 'skipped'> => {
      const v = verifiedUser.get();
      // Uçuştaki indirme yalnızca AYNI kullanıcı ve oturum için paylaşılır; başkasınınki yeni kullanıcıya verilmez.
      const key = v ? `${v.userId}:${v.epoch}` : '';
      if (packageFlight.current && packageFlight.current.key === key) {
        return packageFlight.current.promise;
      }
      const r = repoRef.current;
      // İzni olmayan kullanıcı için paket indirilmez.
      if (!v || !r || !canCollectRef.current) return Promise.resolve('skipped');
      if (!force && Date.now() - lastPackageAt.current < PACKAGE_REFRESH_MIN_MS) {
        return Promise.resolve('skipped');
      }
      const own: { promise?: Promise<'ok' | 'failed' | 'skipped'> } = {};
      const flight = (async (): Promise<'ok' | 'failed' | 'skipped'> => {
        try {
          for (let attempt = 1; ; attempt++) {
            const started = Date.now();
            const seq = sendSeq.current;
            const response = await getMilkCollectorPackage();
            const received = Date.now();
            const still = verifiedUser.get();
            if (!still || still.userId !== v.userId || sessionEpoch.get() !== v.epoch) {
              return 'skipped';
            }
            await r.savePackage(v.userId, toPackageData(response.data as never, started, received));
            lastPackageAt.current = Date.now();
            // Yeni paket = taze sunucu saati: saat geri alma izi sıfırlanır, tarih onayları yeniden istenir.
            lastSeenRef.current = received;
            lastSeenSaved.current = received;
            confirmedDays.current.clear();
            manualShift.current = 0;
            await r.setMeta(clockSeenKey(v.userId), String(received)).catch(() => undefined);
            await reload();
            // İndirme sürerken kayıt gönderildiyse bu paket o kaydı içermeyebilir (hane "Girilmedi" görünürdü): yenile.
            if (engineRef.current?.isRunning) {
              packageSeq.current = seq; // tur bitince, kayıt gönderildiyse yeniden indirilir
              return 'ok';
            }
            if (sendSeq.current === seq || attempt >= 3) return 'ok';
          }
        } catch {
          return 'failed';
        } finally {
          if (packageFlight.current?.promise === own.promise) packageFlight.current = null;
        }
      })();
      own.promise = flight;
      packageFlight.current = { key, promise: flight };
      return flight;
    },
    [reload],
  );

  useEffect(() => {
    refreshPackageRef.current = refreshPackage;
  }, [refreshPackage]);

  /**
   * "Şimdi gönder": telefon "bağlantı yok" dese de yanılıyor olabilir. Önce zararsız bir okuma (paket) denenir; sunucu yanıt
   * verirse bağlantı vardır ve gönderilir. Yanıt yoksa hiçbir satır işaretlenmez, hepsi düzenlenebilir kalır.
   */
  const sendNow = useCallback(async () => {
    if (disconnectedRef.current && (await refreshPackage(true)) === 'ok') {
      disconnectedRef.current = false;
      if (mounted.current) setOnline(true);
    }
    return syncNow();
  }, [refreshPackage, syncNow]);

  // Tetikleyiciler: doğrulanmış kullanıcı belirince, uygulama öne gelince, bağlantı dönünce.
  const verifiedUserId = auth.verifiedUserId;
  useEffect(() => {
    if (!repo || !verifiedUserId) return;
    void syncNow().then(() => refreshPackage(true));
  }, [repo, verifiedUserId, syncNow, refreshPackage]);

  useEffect(() => {
    const sub = AppState.addEventListener('change', (s) => {
      if (s !== 'active') return;
      setToday(correctedToday(offsetRef.current));
      checkClock();
      void reload();
      void syncNow().then(() => refreshPackage());
    });
    const net = NetInfo.addEventListener((state) => {
      disconnectedRef.current = state?.isConnected === false;
      const isOnline = state?.isConnected !== false && state?.isInternetReachable !== false;
      setOnline(isOnline);
      if (isOnline) void syncNow().then(() => refreshPackage());
    });
    return () => {
      sub.remove();
      net?.();
    };
  }, [reload, syncNow, refreshPackage, checkClock]);

  // Gece yarısı (düzeltilmiş saate göre) bugün güncellenir.
  useEffect(() => {
    let timer: ReturnType<typeof setTimeout>;
    const schedule = () => {
      const ms = msUntilTurkeyMidnight(correctedNow(offsetRef.current)) + 500;
      timer = setTimeout(
        () => {
          setToday(correctedToday(offsetRef.current));
          schedule();
        },
        Math.min(ms, 5 * 60 * 1000),
      );
    };
    schedule();
    return () => clearTimeout(timer);
  }, []);

  // ---- yazma işlemleri ----
  const saveEntry = useCallback<OfflineValue['saveEntry']>(
    async (input) => {
      const r = repoRef.current;
      const uid = userIdRef.current;
      const p = pkgRef.current;
      if (!r || !uid) return { kind: 'dbError' };
      if (!p) return { kind: 'noPackage' };
      const at = correctedNow(offsetRef.current);
      if (!isDayAllowed(input.date, correctedToday(offsetRef.current), p.maxBackdateDays)) {
        return { kind: 'notAllowed' };
      }
      if (
        cellOf(p, queueRef.current, input.household.id, input.date, input.session).status !==
        'empty'
      ) {
        return { kind: 'filled' };
      }
      const iso = at.toISOString();
      const row = {
        clientId: newClientId(),
        userId: uid,
        householdId: input.household.id,
        memberNo: input.household.memberNo,
        displayName: input.household.displayName,
        collectionDate: input.date,
        session: input.session,
        kg: input.kg,
        source: input.source,
        deviceReadingId: input.source === 'Device' ? input.deviceReadingId : null,
        measuredAt: clampMeasuredAt(input.measuredAt, at),
        createdAt: iso,
      };
      try {
        const res = await r.insertQueue(row);
        if (!res.ok) return { kind: 'duplicate' };
      } catch {
        return { kind: 'dbError' };
      }
      // "Kaydedildi" ancak yazma bittikten sonra söylenir; gönderim arkada başlar.
      void reload().then(() => syncNow());
      const saved = await r.getQueueRow(uid, row.clientId).catch(() => null);
      return {
        kind: 'saved',
        row: saved ?? {
          ...row,
          status: 'pending',
          problemKind: null,
          attempts: 0,
          sendStarted: false,
          maybeWritten: false,
          lastErrorCode: null,
          lastErrorMessage: null,
          existingRecordId: null,
          existingKg: null,
          existingRecordedByMe: null,
        },
      };
    },
    [reload, syncNow],
  );

  const editEntry = useCallback<OfflineValue['editEntry']>(
    async (clientId, v) => {
      const r = repoRef.current;
      const uid = userIdRef.current;
      if (!r || !uid) return 'error';
      try {
        const ok = await r.updateUnsent(uid, clientId, {
          kg: v.kg,
          source: v.source,
          deviceReadingId: v.source === 'Device' ? v.deviceReadingId : null,
          measuredAt: clampMeasuredAt(v.measuredAt, correctedNow(offsetRef.current)),
        });
        await reload();
        if (ok) void syncNow();
        return ok ? 'ok' : 'locked';
      } catch {
        return 'error';
      }
    },
    [reload, syncNow],
  );

  const deleteEntry = useCallback<OfflineValue['deleteEntry']>(
    async (clientId) => {
      const r = repoRef.current;
      const uid = userIdRef.current;
      if (!r || !uid) return 'error';
      try {
        const ok = await r.deleteUnsent(uid, clientId);
        await reload();
        return ok ? 'ok' : 'locked';
      } catch {
        return 'error';
      }
    },
    [reload],
  );

  const dismissProblem = useCallback(
    async (clientId: string) => {
      const uid = userIdRef.current;
      if (!repoRef.current || !uid) return;
      await repoRef.current.dismissProblem(uid, clientId).catch(() => false);
      await reload();
    },
    [reload],
  );

  const retryProblem = useCallback(
    async (clientId: string) => {
      const uid = userIdRef.current;
      if (!repoRef.current || !uid) return;
      await repoRef.current.retryProblem(uid, clientId).catch(() => false);
      await reload();
      void syncNow();
    },
    [reload, syncNow],
  );

  const value = useMemo<OfflineValue>(
    () => ({
      userId,
      storeError,
      loaded,
      pkg,
      queue,
      lastSyncAt,
      syncing,
      online,
      now,
      clockIssue: clockIssueState,
      checkClock,
      isDateConfirmed,
      confirmDate,
      setTodayManually,
      today,
      saveEntry,
      editEntry,
      deleteEntry,
      dismissProblem,
      retryProblem,
      syncNow: sendNow,
      refreshPackage,
      reload,
    }),
    [
      userId,
      storeError,
      loaded,
      pkg,
      queue,
      lastSyncAt,
      syncing,
      online,
      now,
      clockIssueState,
      checkClock,
      isDateConfirmed,
      confirmDate,
      setTodayManually,
      today,
      saveEntry,
      editEntry,
      deleteEntry,
      dismissProblem,
      retryProblem,
      sendNow,
      refreshPackage,
      reload,
    ],
  );

  return <OfflineContext.Provider value={value}>{children}</OfflineContext.Provider>;
}

export function useOffline(): OfflineValue {
  const ctx = useContext(OfflineContext);
  if (!ctx) throw new Error('useOffline, OfflineProvider içinde kullanılmalı.');
  return ctx;
}
