import dayjs from 'dayjs';
import type {
  CreateVetRecordRequest,
  UpdateVetRecordRequest,
  VetCheckKind,
  VetRecordDetailDto,
} from '../../api/generated/model';
import {
  inTurkey,
  isoToTurkeyWall,
  turkeyNowWall,
  turkeyToday,
  turkeyWallToIso,
} from '../../lib/turkeyTime';
import { buildLineInputs, emptyLine, lineFromDto, type LineDraft, type LineErrors } from './lines';

/** İşlem formunun durumu. Tarih/saat Türkiye duvar saatidir (`YYYY-MM-DD HH:mm`). */
export interface RecordDraft {
  wall: string;
  /** Kullanıcı zamanı elle değiştirdi mi? Değiştirmediyse ilk gönderimde "şimdi" sabitlenir. */
  wallTouched: boolean;
  /** Düzeltmede kayıtlı zaman (ISO); alan değişmediyse aynen gönderilir (saniye kaybı olmaz). */
  originalIso?: string;
  description: string;
  internalNote: string;
  nextCheckDate: string | null;
  nextCheckKind: Exclude<VetCheckKind, null>;
  animalIds: string[];
  lines: LineDraft[];
}

export interface DraftErrors {
  wall?: string;
  description?: string;
  internalNote?: string;
  nextCheckDate?: string;
  party?: string;
  lines?: string;
  lineErrors: Record<string, LineErrors>;
}

export const newDraft = (): RecordDraft => ({
  wall: turkeyNowWall(),
  wallTouched: false,
  description: '',
  internalNote: '',
  nextCheckDate: null,
  nextCheckKind: 'Checkup',
  animalIds: [],
  lines: [emptyLine()],
});

export function draftFromDetail(d: VetRecordDetailDto): RecordDraft {
  return {
    wall: isoToTurkeyWall(d.summary.performedAt),
    wallTouched: false,
    originalIso: d.summary.performedAt,
    description: d.summary.description,
    internalNote: d.internalNote ?? '',
    nextCheckDate: d.summary.nextCheckDate,
    nextCheckKind: d.summary.nextCheckKind ?? 'Checkup',
    animalIds: d.animals.map((a) => a.id),
    lines: d.lines.map(lineFromDto),
  };
}

export function validateDraft(
  draft: RecordDraft,
  opts: { needsParty: boolean; hasParty: boolean },
  now: Date = new Date(),
): { errors: DraftErrors; ok: boolean; lineInputs: ReturnType<typeof buildLineInputs>['inputs'] } {
  const errors: DraftErrors = { lineErrors: {} };
  if (opts.needsParty && !opts.hasParty) errors.party = 'Müşteri seçin.';
  if (!dayjs(draft.wall, 'YYYY-MM-DD HH:mm', true).isValid()) errors.wall = 'Tarih ve saat seçin.';
  else if (new Date(turkeyWallToIso(draft.wall)).getTime() > now.getTime() + 5 * 60_000)
    errors.wall = 'İşlem zamanı gelecekte olamaz.';
  if (draft.description.trim() === '') errors.description = 'İşlem açıklaması zorunludur.';
  else if (draft.description.length > 1000) errors.description = 'En fazla 1000 karakter.';
  if (draft.internalNote.length > 1000) errors.internalNote = 'En fazla 1000 karakter.';
  if (draft.nextCheckDate) {
    if (draft.nextCheckDate < draft.wall.slice(0, 10))
      errors.nextCheckDate = 'Sonraki kontrol tarihi işlem gününden önce olamaz.';
    else if (draft.nextCheckDate > inTurkey(now).add(3, 'year').format('YYYY-MM-DD'))
      errors.nextCheckDate = 'Sonraki kontrol tarihi en fazla 3 yıl sonrası olabilir.';
  }
  if (draft.lines.length === 0) errors.lines = 'En az bir kalem ekleyin.';
  const built = buildLineInputs(draft.lines);
  errors.lineErrors = built.errors;
  const ok =
    !errors.party &&
    !errors.wall &&
    !errors.description &&
    !errors.internalNote &&
    !errors.nextCheckDate &&
    !errors.lines &&
    built.ok;
  return { errors, ok, lineInputs: built.inputs };
}

type CommonBody = Pick<
  UpdateVetRecordRequest,
  | 'performedAt'
  | 'description'
  | 'internalNote'
  | 'nextCheckDate'
  | 'nextCheckKind'
  | 'animalIds'
  | 'lines'
>;

function commonBody(draft: RecordDraft, lines: CommonBody['lines']): CommonBody {
  return {
    // Saat sunucuya HER ZAMAN açık gider: aynı requestId ile yeniden deneme aynı içeriği taşır (idempotent özet).
    performedAt:
      draft.originalIso && !draft.wallTouched ? draft.originalIso : turkeyWallToIso(draft.wall),
    description: draft.description.trim(),
    internalNote: draft.internalNote.trim() === '' ? null : draft.internalNote.trim(),
    nextCheckDate: draft.nextCheckDate,
    nextCheckKind: draft.nextCheckDate ? draft.nextCheckKind : null,
    animalIds: draft.animalIds,
    lines,
  };
}

export function toCreateRequest(
  draft: RecordDraft,
  party: { kind: 'Household' | 'Customer'; id: string },
  lines: CommonBody['lines'],
  requestId: string,
): CreateVetRecordRequest {
  return {
    requestId,
    householdId: party.kind === 'Household' ? party.id : null,
    customerId: party.kind === 'Customer' ? party.id : null,
    ...commonBody(draft, lines),
  };
}

export function toUpdateRequest(
  draft: RecordDraft,
  lines: CommonBody['lines'],
  reason: string,
): UpdateVetRecordRequest {
  return { ...commonBody(draft, lines), reason };
}

export { turkeyToday };
