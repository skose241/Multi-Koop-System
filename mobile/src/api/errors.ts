import type { ApiErrorCode, ApiProblem, ApiProblemExistingRecord } from './generated/model';

/** Alan adı -> mesajlar (ApiProblem.errors ile aynı biçim). */
export type ApiFieldErrors = Record<string, string[]>;

/** Ağ hatası için istemci tarafı kodu (sunucudan gelmez). */
export const NETWORK_ERROR_CODE = 'network_error';

/** Telefonun güvenli deposu (SecureStore) okunamadı/yazılamadı (istemci tarafı kodu). */
export const STORAGE_ERROR_CODE = 'storage_error';

export type ApiErrorClientCode =
  ApiErrorCode | typeof NETWORK_ERROR_CODE | typeof STORAGE_ERROR_CODE;

export interface ApiErrorInit extends Partial<Pick<ApiProblem, 'title' | 'detail' | 'traceId'>> {
  status: number;
  code?: ApiErrorClientCode;
  fieldErrors?: ApiFieldErrors;
  existingRecord?: ApiProblemExistingRecord;
  existingAdvanceId?: string;
  existingSaleId?: string;
}

/** Backend ProblemDetails yanıtından üretilen tipli hata. */
export class ApiError extends Error {
  readonly status: number;
  readonly title?: string;
  readonly detail?: string;
  readonly code?: ApiErrorClientCode;
  readonly traceId?: string;
  readonly fieldErrors: ApiFieldErrors;
  /** Süt kaydı çakışmalarında (409) sunucunun gönderdiği mevcut kayıt özeti. */
  readonly existingRecord?: ApiProblemExistingRecord;
  /** `advance_open_exists` (409): hanenin zaten açık olan avans talebinin kimliği. */
  readonly existingAdvanceId?: string;
  /** `receipt_no_exists` (409): aynı fiş numaralı mevcut veresiye satışın kimliği. */
  readonly existingSaleId?: string;

  constructor(init: ApiErrorInit) {
    super(init.detail ?? init.title ?? `API hatası (${init.status})`);
    this.name = 'ApiError';
    this.status = init.status;
    this.title = init.title;
    this.detail = init.detail;
    this.code = init.code;
    this.traceId = init.traceId;
    this.fieldErrors = init.fieldErrors ?? {};
    this.existingRecord = init.existingRecord;
    this.existingAdvanceId = init.existingAdvanceId;
    this.existingSaleId = init.existingSaleId;
  }

  /** Ağa hiç ulaşılamadığını (status 0) belirtir. */
  get isNetworkError(): boolean {
    return this.status === 0;
  }

  /**
   * Gönderimin sonucu BELİRSİZ mi? Ağa ulaşılamadı (status 0) ya da yanıt uygulamanın kendisinden gelmedi:
   * uygulamanın her hata yanıtı `code` taşıyan ApiProblem'dir; `code`suz 5xx (502/503/504 ara sunucu, gövdesiz 500)
   * isteğin sunucuya ulaşıp işlenmiş olabileceği anlamına gelir. Uygulamanın kendi kesin hataları (code'lu) belirsiz DEĞİLDİR.
   */
  get isOutcomeUncertain(): boolean {
    return this.status === 0 || (this.status >= 500 && this.code === undefined);
  }

  /** ProblemDetails gövdesinden (veya gövdesiz yanıttan) ApiError üretir. */
  static fromProblem(status: number, body: unknown): ApiError {
    if (body && typeof body === 'object') {
      const b = body as Record<string, unknown>;
      return new ApiError({
        status: typeof b.status === 'number' ? b.status : status,
        title: typeof b.title === 'string' ? b.title : undefined,
        detail: typeof b.detail === 'string' ? b.detail : undefined,
        code: typeof b.code === 'string' ? (b.code as ApiErrorCode) : undefined,
        traceId: typeof b.traceId === 'string' ? b.traceId : undefined,
        fieldErrors: parseFieldErrors(b.errors),
        existingRecord:
          b.existingRecord && typeof b.existingRecord === 'object'
            ? (b.existingRecord as ApiProblemExistingRecord)
            : undefined,
        existingAdvanceId:
          typeof b.existingAdvanceId === 'string' ? b.existingAdvanceId : undefined,
        existingSaleId: typeof b.existingSaleId === 'string' ? b.existingSaleId : undefined,
      });
    }
    return new ApiError({ status });
  }
}

function parseFieldErrors(errors: unknown): ApiFieldErrors {
  const result: ApiFieldErrors = {};
  if (errors && typeof errors === 'object') {
    for (const [field, messages] of Object.entries(errors as Record<string, unknown>)) {
      if (Array.isArray(messages)) result[field] = messages.filter((m) => typeof m === 'string');
      else if (typeof messages === 'string') result[field] = [messages];
    }
  }
  return result;
}
