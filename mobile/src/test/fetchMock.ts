export interface RecordedRequest {
  method: string;
  path: string;
  query: URLSearchParams;
  headers: Headers;
  body: unknown;
}

type Reply = Response | Error | Promise<Response | Error>;
type Handler = (req: RecordedRequest) => Reply;

export function json(status: number, body?: unknown): Response {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

export function problem(status: number, code: string, detail?: string): Response {
  return json(status, { status, code, detail, title: detail });
}

export const tokens = (n: string, extra: Record<string, unknown> = {}) => ({
  accessToken: `access-${n}`,
  accessTokenExpiresAt: '2030-01-01T00:00:00Z',
  refreshToken: `refresh-${n}`,
  refreshTokenExpiresAt: '2030-01-01T00:00:00Z',
  deviceToken: null,
  ...extra,
});

/**
 * Yol (ör. `POST /api/auth/login`) bazlı sahte fetch. Gelen istekler `requests` içinde tutulur.
 * İşleyici Error döndürürse ağ hatası (fetch reddi) olur.
 */
export function mockFetch(routes: Record<string, Handler>) {
  const requests: RecordedRequest[] = [];
  const fn = jest.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input));
    const req: RecordedRequest = {
      method: (init?.method ?? 'GET').toUpperCase(),
      path: url.pathname,
      query: url.searchParams,
      headers: new Headers(init?.headers),
      body: typeof init?.body === 'string' ? JSON.parse(init.body) : undefined,
    };
    requests.push(req);
    const handler = routes[`${req.method} ${req.path}`];
    if (!handler) throw new Error(`Beklenmeyen istek: ${req.method} ${req.path}`);
    const aborted = new Promise<never>((_, reject) => {
      const abort = () => reject(Object.assign(new Error('Aborted'), { name: 'AbortError' }));
      if (init?.signal?.aborted) abort();
      init?.signal?.addEventListener('abort', abort);
    });
    const reply = await Promise.race([handler(req), aborted]);
    if (reply instanceof Error) throw reply;
    return reply;
  });
  global.fetch = fn as unknown as typeof fetch;
  return {
    requests,
    count: (key: string) => requests.filter((r) => `${r.method} ${r.path}` === key).length,
    of: (key: string) => requests.filter((r) => `${r.method} ${r.path}` === key),
  };
}
