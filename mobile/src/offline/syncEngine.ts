import { ApiError, NETWORK_ERROR_CODE } from '../api/errors';
import type {
  ExistingMilkRecordInfo,
  MilkBatchItemDto,
  MilkBatchResultDto,
  MilkRecordDto,
  RecordMilkBatchRequest,
  RecordMilkItem,
} from '../api/generated/model';
import { safeMeasuredAt } from './clock';
import { NETWORK_TEXT, SERVER_TEXT, classifyHttpFailure, classifyItemError } from './errors';
import { DEFAULT_BATCH_SIZE, RETRY_DELAYS_SEC } from './limits';
import { normalizeDecimal } from './kg';
import { lastSyncKey, type MarkedRow, type OfflineRepo, type ResultOp } from './repo';
import type { PkgRecord, QueueRow } from './types';

export interface SyncSession {
  userId: string;
  epoch: number;
}

export interface SyncDeps {
  repo: OfflineRepo;
  /** Toplu gönderim; hata durumunda ApiError fırlatır. */
  send: (request: RecordMilkBatchRequest) => Promise<MilkBatchResultDto>;
  /** Doğrulanmış (sunucunun kimliğini onayladığı) güncel oturum; yoksa null (gönderilmez). */
  getSession: () => SyncSession | null;
  /** Bağlantı kesin yok mu (NetInfo isConnected === false)? Evetse hiçbir satır "gönderilmeye başladı" işaretlenmez. */
  isOffline?: () => boolean;
  /** Düzeltilmiş "şimdi" (sunucu saatine göre). */
  now: () => Date;
  /** Telefon saati güvenilmez mi? Öyleyse ölçüm saati gönderilmez (sunucu "gelecekte" diye reddederdi). */
  isClockUnreliable?: () => boolean;
  /** Her yazmadan sonra (ekran yenilensin). */
  onChange?: () => void;
  /** Her tur sonunda. */
  onRound?: (summary: RoundSummary) => void;
  setTimer?: (fn: () => void, ms: number) => unknown;
  clearTimer?: (handle: unknown) => void;
}

export interface RoundSummary {
  /** Çalışılacak oturum yoktu (giriş yapılmamış / doğrulanmamış). */
  noSession: boolean;
  requests: number;
  sent: number;
  conflicts: number;
  /** Kalıcı/bilinmeyen hatayla sorunlu olanlar. */
  problems: number;
  /** Geçici hatayla bekleyenler. */
  transient: number;
  /** Yanıtta bulunmayan (bekleyen kalan) satırlar. */
  missing: number;
  network: boolean;
  server: boolean;
  auth: boolean;
  stale: boolean;
  dbError: boolean;
}

const emptySummary = (): RoundSummary => ({
  noSession: false,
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
});

const mergeSummary = (a: RoundSummary, b: RoundSummary): RoundSummary => ({
  noSession: a.noSession && b.noSession,
  requests: a.requests + b.requests,
  sent: a.sent + b.sent,
  conflicts: a.conflicts + b.conflicts,
  problems: a.problems + b.problems,
  transient: a.transient + b.transient,
  missing: a.missing + b.missing,
  network: a.network || b.network,
  server: a.server || b.server,
  auth: a.auth || b.auth,
  stale: a.stale || b.stale,
  dbError: a.dbError || b.dbError,
});

/** Yeniden deneme gerektiren bir durum var mı? */
export const needsRetry = (s: RoundSummary) =>
  s.network || s.server || s.transient > 0 || s.missing > 0 || s.dbError;

type ChunkResult = 'continue' | 'stop';

export function toBatchItem(row: QueueRow, now: Date, clockUnreliable = false): RecordMilkItem {
  return {
    clientId: row.clientId,
    householdId: row.householdId,
    collectionDate: row.collectionDate,
    session: row.session,
    // Metinden sayıya yalnızca dönüştürme (en çok 3 ondalık, tam gösterilir); hesap yapılmaz.
    kg: Number(row.kg),
    measuredAt: clockUnreliable ? null : safeMeasuredAt(row.measuredAt, now),
    source: row.source,
    deviceReadingId: row.source === 'Device' ? row.deviceReadingId : null,
  };
}

function recordFromDto(dto: MilkRecordDto | null, row: QueueRow): PkgRecord {
  if (dto) {
    return {
      id: dto.id,
      clientId: dto.clientId,
      householdId: dto.householdId,
      memberNo: dto.memberNo || row.memberNo,
      displayName: dto.householdName || row.displayName,
      collectionDate: dto.collectionDate,
      session: dto.session,
      kg: normalizeDecimal(dto.kg),
      recordedByMe: true,
      isOffRoute: dto.isOffRoute,
      isCorrected: Number(dto.revision) > 0,
      canCorrect: true,
    };
  }
  // Sunucu kaydı döndürmediyse: yerel değerle işaretle; paket yenilenince düzelir.
  return {
    id: row.clientId,
    clientId: row.clientId,
    householdId: row.householdId,
    memberNo: row.memberNo,
    displayName: row.displayName,
    collectionDate: row.collectionDate,
    session: row.session,
    kg: row.kg,
    recordedByMe: true,
    isOffRoute: false,
    isCorrected: false,
    canCorrect: false,
  };
}

function recordFromExisting(e: ExistingMilkRecordInfo, row: QueueRow): PkgRecord {
  return {
    id: e.id,
    clientId: null,
    householdId: row.householdId,
    memberNo: row.memberNo,
    displayName: row.displayName,
    collectionDate: e.collectionDate,
    session: e.session,
    kg: normalizeDecimal(e.kg),
    recordedByMe: e.recordedByMe,
    isOffRoute: false,
    isCorrected: false,
    canCorrect: e.recordedByMe,
  };
}

/**
 * Eşitleme motoru. Aynı anda TEK tur çalışır; sürerken gelen istek bir tur daha çalıştırır. Başarısız denemeler artan
 * aralıkla yinelenir (uygulama açıkken). Sonuç `clientId` ile eşleşir; yanıtta bulunmayan satır bekleyen kalır.
 */
export class SyncEngine {
  private running: Promise<RoundSummary> | null = null;
  private rerun = false;
  private failures = 0;
  private timer: unknown = null;
  private disposed = false;

  constructor(private readonly deps: SyncDeps) {}

  get isRunning() {
    return this.running !== null;
  }

  /**
   * Eşitlemeyi başlatır; çalışan varsa bir tur daha ister ve tamamı bitince çözülür.
   * Zamanlayıcıdan gelmeyen her çağrı bekleme aralığını sıfırlar (kullanıcı/öne gelme/bağlantı).
   */
  trigger(options: { fromTimer?: boolean } = {}): Promise<RoundSummary> {
    if (this.disposed) return Promise.resolve({ ...emptySummary(), noSession: true });
    if (!options.fromTimer) {
      this.failures = 0;
      this.clearTimer();
    }
    if (this.running) {
      this.rerun = true;
      return this.running;
    }
    const run = (async () => {
      let total: RoundSummary = { ...emptySummary(), noSession: true };
      for (;;) {
        this.rerun = false;
        let summary: RoundSummary;
        try {
          summary = await this.round();
        } catch {
          summary = { ...emptySummary(), dbError: true };
        }
        total = mergeSummary(total, summary);
        this.afterRound(summary);
        if (!this.rerun || this.disposed) {
          // Kontrol ve bırakma AYNI eşzamanlı adımda: arada gelen istek kaybolmaz.
          this.running = null;
          return total;
        }
      }
    })();
    this.running = run;
    return run;
  }

  dispose() {
    this.disposed = true;
    this.clearTimer();
  }

  private clearTimer() {
    if (this.timer !== null) {
      (this.deps.clearTimer ?? clearTimeout)(this.timer as never);
      this.timer = null;
    }
  }

  private afterRound(summary: RoundSummary) {
    try {
      this.deps.onRound?.(summary);
    } catch {
      // arayüz hatası eşitlemeyi bozmasın
    }
    this.clearTimer();
    if (this.disposed || summary.noSession || summary.auth || summary.stale) return;
    if (!needsRetry(summary)) {
      this.failures = 0;
      return;
    }
    const delays = RETRY_DELAYS_SEC;
    const sec = delays[Math.min(this.failures, delays.length - 1)] ?? 300;
    this.failures += 1;
    this.timer = (this.deps.setTimer ?? setTimeout)(() => {
      this.timer = null;
      void this.trigger({ fromTimer: true });
    }, sec * 1000);
  }

  private still(ctx: SyncSession): boolean {
    const now = this.deps.getSession();
    return !!now && now.userId === ctx.userId && now.epoch === ctx.epoch;
  }

  private async round(): Promise<RoundSummary> {
    const ctx = this.deps.getSession();
    const summary = emptySummary();
    if (!ctx) return { ...summary, noSession: true };
    const rows = await this.deps.repo.listSendable(ctx.userId);
    if (rows.length === 0) return summary;
    if (this.deps.isOffline?.()) {
      // Bağlantı yok: istek denenmez, satırlar işaretlenmez (düzenlenebilir kalır).
      summary.network = true;
      return summary;
    }
    const pkg = await this.deps.repo.getPackage(ctx.userId).catch(() => null);
    const size = Math.max(1, Math.min(Number(pkg?.maxBatchSize) || DEFAULT_BATCH_SIZE, 500));
    for (let i = 0; i < rows.length; i += size) {
      const chunk = rows.slice(i, i + size);
      // İSTEK ÖNCESİ kontrol: oturum/kullanıcı değiştiyse bu kullanıcının satırları yeni belirteçle gönderilmez.
      if (!this.still(ctx)) {
        summary.stale = true;
        break;
      }
      const r = await this.sendChunk(
        ctx,
        chunk.map((c) => c.clientId),
        summary,
      );
      this.deps.onChange?.();
      if (r === 'stop') break;
    }
    return summary;
  }

  private async sendChunk(
    ctx: SyncSession,
    ids: string[],
    summary: RoundSummary,
  ): Promise<ChunkResult> {
    const repo = this.deps.repo;
    let marked: MarkedRow[];
    try {
      marked = await repo.markSending(ctx.userId, ids);
    } catch {
      summary.dbError = true;
      return 'stop';
    }
    if (marked.length === 0) return 'continue';
    // Kalıcı işaretten SONRA tekrar kontrol: bu noktada henüz hiçbir şey gönderilmedi, güvenle bırakılabilir.
    if (!this.still(ctx)) {
      await repo
        .releaseSending(
          ctx.userId,
          marked.map((r) => r.clientId),
        )
        .catch(() => undefined);
      summary.stale = true;
      return 'stop';
    }
    const now = this.deps.now();
    const unreliable = this.deps.isClockUnreliable?.() ?? false;
    summary.requests += 1;
    let response: MilkBatchResultDto;
    try {
      response = await this.deps.send({
        items: marked.map((r) => toBatchItem(r, now, unreliable)),
      });
    } catch (e) {
      return this.handleFailure(ctx, marked, e, summary);
    }
    // Sözleşmeye uymayan 200 (ör. captive portal HTML'i): sonuç yok sayılır, satırlar işaretli bekler, yeniden denenir.
    if (!response || !Array.isArray((response as MilkBatchResultDto).results)) {
      try {
        await repo.noteFailure(
          ctx.userId,
          marked.map((r) => r.clientId),
          { code: 'bad_response', message: SERVER_TEXT },
        );
      } catch {
        summary.dbError = true;
      }
      summary.server = true;
      return 'stop';
    }
    await this.applyResults(ctx, marked, response.results, summary);
    return 'continue';
  }

  private async handleFailure(
    ctx: SyncSession,
    marked: MarkedRow[],
    error: unknown,
    summary: RoundSummary,
  ): Promise<ChunkResult> {
    const repo = this.deps.repo;
    const ids = marked.map((r) => r.clientId);
    const status = error instanceof ApiError ? error.status : 0;
    // 401/403/413 kod aranmadan tanınır: sunucu bunları gövdesiz de verebilir ve istek işlenmemiştir. 400/422 ise yalnızca
    // bizim ProblemDetails kodumuzu taşıyorsa rettir; kodsuz olanı (proxy, captive portal) satırı sorunlu yapmaz, bekler.
    // (Önceki denemesi bilinmeyen satır her durumda `maybe_written` ile korunur.)
    const hasCode = error instanceof ApiError && !!error.code && error.code !== NETWORK_ERROR_CODE;
    const bodyless = status === 401 || status === 403 || status === 413;
    const cls = hasCode || bodyless ? classifyHttpFailure(status) : { kind: 'retry' as const };
    try {
      if (cls.kind === 'auth') {
        // İstek işlenmedi; oturum bekleniyor. Kuyruk aynen kalır.
        await repo.releaseSending(ctx.userId, ids, {
          code: `http_${status}`,
          message: null,
        });
        summary.auth = true;
        return 'stop';
      }
      if (cls.kind === 'rejected') {
        await repo.releaseSending(ctx.userId, ids);
        if (marked.length === 1) {
          // Bozuk satır tek başına kaldı: sorunlu görünür (sonsuz döngü yok). Sonucu bilinmeyen satırın "yazılı olabilir"
          // işareti kalır; yalnızca sunucudan bu clientId için kesin sonuç gelince kapanır.
          const row = marked[0]!;
          await repo.rejectRequest(
            ctx.userId,
            row.clientId,
            `http_${status}`,
            'Sunucu bu kaydı kabul etmedi.',
          );
          summary.problems += 1;
          return 'continue';
        }
        // Parçayı böl: bozuk satır ayıklanır, kalanlar gönderilir.
        const mid = Math.ceil(ids.length / 2);
        for (const half of [ids.slice(0, mid), ids.slice(mid)]) {
          if (!this.still(ctx)) {
            summary.stale = true;
            return 'stop';
          }
          const r = await this.sendChunk(ctx, half, summary);
          if (r === 'stop') return 'stop';
        }
        return 'continue';
      }
      // Ağ yok, zaman aşımı, 5xx, 429...: sunucu yazmış OLABİLİR; işaret kalır, aynı clientId ve veriyle tekrarlanır.
      const isNetwork =
        status === 0 || (error instanceof ApiError && error.code === NETWORK_ERROR_CODE);
      await repo.noteFailure(ctx.userId, ids, {
        code: isNetwork ? NETWORK_ERROR_CODE : `http_${status}`,
        message: isNetwork ? NETWORK_TEXT : SERVER_TEXT,
      });
      if (isNetwork) summary.network = true;
      else summary.server = true;
    } catch {
      summary.dbError = true;
    }
    return 'stop';
  }

  private async applyResults(
    ctx: SyncSession,
    marked: QueueRow[],
    results: MilkBatchItemDto[],
    summary: RoundSummary,
  ) {
    const repo = this.deps.repo;
    const byId = new Map(results.map((r) => [String(r.clientId).toLowerCase(), r]));
    const ops: ResultOp[] = [];
    let sent = 0;
    const counts = { conflicts: 0, problems: 0, transient: 0 };
    for (const row of marked) {
      const r = byId.get(row.clientId.toLowerCase());
      if (!r) {
        summary.missing += 1; // yanıtta yok: bekleyen kalır (işaret de kalır)
        continue;
      }
      switch (r.outcome) {
        case 'Created':
        case 'AlreadyExisted':
          ops.push({ kind: 'sent', clientId: row.clientId, record: recordFromDto(r.record, row) });
          sent += 1;
          break;
        case 'Conflict': {
          const e = r.existingRecord;
          ops.push({
            kind: 'conflict',
            clientId: row.clientId,
            existing: e
              ? { id: e.id, kg: normalizeDecimal(e.kg), recordedByMe: e.recordedByMe }
              : null,
            record: e ? recordFromExisting(e, row) : null,
            message: r.message ?? '',
          });
          counts.conflicts += 1;
          break;
        }
        case 'Error': {
          const info = classifyItemError(r.errorCode, r.message);
          ops.push({
            kind: 'error',
            clientId: row.clientId,
            record: null,
            resolution: { kind: info.kind, code: r.errorCode, message: info.text },
          });
          if (info.kind === 'transient') counts.transient += 1;
          else counts.problems += 1;
          break;
        }
        default:
          // Tanınmayan sonuç türü: kayıt kaybolmaz, bekler.
          summary.missing += 1;
      }
    }
    // Tüm sonuçlar TEK transaction'da; yazılamayan satır diğerlerini kaybettirmez (bekler, aynı clientId ile tekrarlanır).
    let failed: string[];
    try {
      failed = await repo.applyResults(ctx.userId, ops);
    } catch {
      summary.dbError = true;
      return;
    }
    if (failed.length > 0) summary.dbError = true;
    const failedSet = new Set(failed.map((f) => f.toLowerCase()));
    const okOps = ops.filter((o) => !failedSet.has(o.clientId.toLowerCase()));
    summary.sent += okOps.filter((o) => o.kind === 'sent').length;
    summary.conflicts += okOps.filter((o) => o.kind === 'conflict').length;
    summary.problems += okOps.filter(
      (o) => o.kind === 'error' && o.resolution.kind !== 'transient',
    ).length;
    summary.transient += okOps.filter(
      (o) => o.kind === 'error' && o.resolution.kind === 'transient',
    ).length;
    if (sent > 0 && okOps.some((o) => o.kind === 'sent')) {
      try {
        await repo.setMeta(lastSyncKey(ctx.userId), this.deps.now().toISOString());
      } catch {
        // önemsiz
      }
    }
  }
}
