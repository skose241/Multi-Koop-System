export interface ApiFieldErrors {
  [field: string]: string[];
}

export interface ApiErrorInit {
  status: number;
  title?: string;
  detail?: string;
  code?: string;
  fieldErrors?: ApiFieldErrors;
}

/** Backend ProblemDetails yanıtından üretilen tipli hata. */
export class ApiError extends Error {
  readonly status: number;
  readonly title?: string;
  readonly detail?: string;
  readonly code?: string;
  readonly fieldErrors: ApiFieldErrors;

  constructor(init: ApiErrorInit) {
    super(init.detail ?? init.title ?? `API hatası (${init.status})`);
    this.name = 'ApiError';
    this.status = init.status;
    this.title = init.title;
    this.detail = init.detail;
    this.code = init.code;
    this.fieldErrors = init.fieldErrors ?? {};
  }

  /** Ağa hiç ulaşılamadığını (status 0) belirtir. */
  get isNetworkError(): boolean {
    return this.status === 0;
  }

  /** ProblemDetails gövdesinden (veya gövdesiz yanıttan) ApiError üretir. */
  static fromProblem(status: number, body: unknown): ApiError {
    if (body && typeof body === 'object') {
      const b = body as Record<string, unknown>;
      return new ApiError({
        status: typeof b.status === 'number' ? b.status : status,
        title: typeof b.title === 'string' ? b.title : undefined,
        detail: typeof b.detail === 'string' ? b.detail : undefined,
        code: typeof b.code === 'string' ? b.code : undefined,
        fieldErrors: parseFieldErrors(b.errors),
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
