import { DatabaseSync } from 'node:sqlite';
import { ApiError, NETWORK_ERROR_CODE } from '../api/errors';
import type {
  MilkBatchItemDto,
  MilkBatchResultDto,
  RecordMilkBatchRequest,
} from '../api/generated/model';
import { OfflineRepo } from '../offline/repo';
import { migrate } from '../offline/schema';
import { SqlDb } from '../offline/sqlite';
import type { NewQueueRow, PackageData } from '../offline/types';
import { nodeRawDb } from './nodeSqlite';

/** Gerçek SQLite (bellekte). `reopen()`: aynı veriyi gören YENİ bağlantı sarmalayıcısı ("uygulama yeniden başladı"). */
export async function openTestRepo() {
  const raw = new DatabaseSync(':memory:');
  const open = async () => {
    const db = new SqlDb(nodeRawDb(raw));
    await migrate(db);
    return new OfflineRepo(db);
  };
  return { raw, repo: await open(), reopen: open };
}

export const USER_A = 'user-a';
export const USER_B = 'user-b';

export const HOUSEHOLDS = [
  { id: 'h1', memberNo: '1001', displayName: 'Ali Yılmaz' },
  { id: 'h2', memberNo: '1002', displayName: 'Işık Şahin' },
  { id: 'h3', memberNo: '1003', displayName: 'Çiğdem Öztürk' },
  { id: 'h4', memberNo: '1004', displayName: 'İbrahim Gül' },
];

export function makePackage(over: Partial<PackageData> = {}): PackageData {
  return {
    downloadedAt: '2026-12-10T09:00:00.000Z',
    clockOffsetMs: 0,
    serverToday: '2026-12-10',
    maxBackdateDays: 2,
    maxKg: '2000',
    maxBatchSize: 200,
    routes: [{ id: 'r1', name: 'Merkez', householdIds: ['h1', 'h2', 'h3'] }],
    households: HOUSEHOLDS,
    records: [],
    ...over,
  };
}

let seq = 0;
export function newRow(over: Partial<NewQueueRow> = {}): NewQueueRow {
  seq += 1;
  return {
    clientId: `00000000-0000-4000-8000-${String(seq).padStart(12, '0')}`,
    userId: USER_A,
    householdId: 'h1',
    memberNo: '1001',
    displayName: 'Ali Yılmaz',
    collectionDate: '2026-12-10',
    session: 'Morning',
    kg: '12.5',
    source: 'Manual',
    deviceReadingId: null,
    measuredAt: '2026-12-10T05:00:00.000Z',
    createdAt: '2026-12-10T05:00:00.000Z',
    ...over,
  };
}

interface ServerRecord {
  id: string;
  clientId: string;
  householdId: string;
  date: string;
  session: string;
  kg: number;
  by: string;
}

/**
 * Sunucu benzetimi (süt toplu uç sözleşmesi): clientId idempotent, hücre tekil, fiyat yoksa Error, geri tarih sınırı,
 * tüm istek 400 (poison), yanıt kaybı (ağ hatası ama kayıt yazıldı).
 */
/** Sunucunun ProblemDetails kodu (5xx kodsuz olabilir). */
const codeFor = (status: number) =>
  status === 401
    ? 'unauthorized'
    : status === 403
      ? 'forbidden'
      : status >= 400 && status < 500
        ? 'bad_request'
        : undefined;

export class FakeServer {
  records: ServerRecord[] = [];
  calls: RecordMilkBatchRequest[] = [];
  priceDefined = true;
  today = '2026-12-10';
  maxBatch = 200;
  mode:
    null | 'network-before' | 'network-after' | 'html200' | { status: number; codeless?: boolean } =
    null;
  poison = new Set<string>();
  unknownCode: string | null = null;
  caller = USER_A;
  gate: Promise<void> | null = null;
  /** Önceden sunucuda duran (başka toplayıcının) kayıtlar için. */
  seed(r: Omit<ServerRecord, 'id'>) {
    this.records.push({ ...r, id: `srv-${this.records.length + 1}` });
  }

  send = async (req: RecordMilkBatchRequest): Promise<MilkBatchResultDto> => {
    this.calls.push(JSON.parse(JSON.stringify(req)));
    if (this.gate) await this.gate;
    if (this.mode === 'network-before') throw new ApiError({ status: 0, code: NETWORK_ERROR_CODE });
    if (this.mode === 'html200') return undefined as never; // captive portal: gövde sözleşmeye uymaz
    if (this.mode && typeof this.mode === 'object')
      throw new ApiError({
        status: this.mode.status,
        code: this.mode.codeless ? undefined : codeFor(this.mode.status),
      });
    if (req.items.length > this.maxBatch) throw new ApiError({ status: 400, code: 'bad_request' });
    if (req.items.some((i) => this.poison.has(i.clientId)))
      throw new ApiError({ status: 400, code: 'bad_request' });
    const results: MilkBatchItemDto[] = req.items.map((i) => this.process(i));
    if (this.mode === 'network-after') throw new ApiError({ status: 0, code: NETWORK_ERROR_CODE });
    return {
      results,
      created: 0,
      alreadyExisted: 0,
      conflicts: 0,
      errors: 0,
    } as MilkBatchResultDto;
  };

  private toDto(r: ServerRecord) {
    return {
      id: r.id,
      clientId: r.clientId,
      householdId: r.householdId,
      memberNo: '1001',
      householdName: 'Ali Yılmaz',
      collectionDate: r.date,
      session: r.session,
      readKg: r.kg,
      correctedKg: null,
      kg: r.kg,
      revision: 0,
      source: 'Manual',
      isOffRoute: false,
      collectorName: null,
      measuredAt: '2026-12-10T05:00:00Z',
      createdAt: '2026-12-10T05:00:00Z',
      lastCorrectedAt: null,
    } as never;
  }

  private process(i: RecordMilkBatchRequest['items'][number]): MilkBatchItemDto {
    const mk = (over: Partial<MilkBatchItemDto>): MilkBatchItemDto => ({
      clientId: i.clientId,
      outcome: 'Created',
      record: null,
      errorCode: null,
      message: null,
      existingRecord: null,
      ...over,
    });
    const byClient = this.records.find((r) => r.clientId === i.clientId);
    if (byClient) {
      const same =
        byClient.householdId === i.householdId &&
        byClient.date === i.collectionDate &&
        byClient.session === i.session &&
        byClient.kg === Number(i.kg);
      return same
        ? mk({ outcome: 'AlreadyExisted', record: this.toDto(byClient) })
        : mk({
            outcome: 'Conflict',
            errorCode: 'client_id_conflict',
            message: 'Bu istemci kimliği farklı bir kayıt için kullanılmış.',
            existingRecord: this.existing(byClient),
          });
    }
    if (this.unknownCode) {
      return mk({ outcome: 'Error', errorCode: this.unknownCode, message: 'Garip hata' });
    }
    const cell = this.records.find(
      (r) =>
        r.householdId === i.householdId && r.date === i.collectionDate && r.session === i.session,
    );
    if (cell) {
      return mk({
        outcome: 'Conflict',
        errorCode: 'milk_record_exists',
        message: 'Bu sağım için kayıt zaten var.',
        existingRecord: this.existing(cell),
      });
    }
    const back = (Date.parse(this.today) - Date.parse(i.collectionDate)) / 86_400_000;
    if (back > 2) {
      return mk({ outcome: 'Error', errorCode: 'milk_backdate_limit', message: 'Geri tarih.' });
    }
    if (!this.priceDefined) {
      return mk({ outcome: 'Error', errorCode: 'price_not_defined', message: 'Fiyat yok.' });
    }
    const rec: ServerRecord = {
      id: `srv-${this.records.length + 1}`,
      clientId: i.clientId,
      householdId: i.householdId,
      date: i.collectionDate,
      session: i.session,
      kg: Number(i.kg),
      by: this.caller,
    };
    this.records.push(rec);
    return mk({ outcome: 'Created', record: this.toDto(rec) });
  }

  private existing(r: ServerRecord) {
    return {
      id: r.id,
      collectionDate: r.date,
      session: r.session,
      kg: r.kg,
      recordedAt: '2026-12-10T05:00:00Z',
      recordedByMe: r.by === this.caller,
    } as never;
  }
}
