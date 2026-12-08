import { http, HttpResponse } from 'msw';
import { API_URL, server } from './server';

export const tokens = (accessToken = 'test-access-token') => ({
  accessToken,
  accessTokenExpiresAt: '2030-01-01T00:00:00Z',
  refreshToken: null,
  refreshTokenExpiresAt: '2030-01-01T00:00:00Z',
  deviceToken: null,
});

export function meResponse(permissions: string[], extra: Record<string, unknown> = {}) {
  return {
    userId: 'u-1',
    fullName: 'Test Kullanıcı',
    householdId: 'h-own',
    permissions,
    ...extra,
  };
}

/** Oturum açık kullanıcı: refresh çerezi geçerli, /api/me verilen izinleri döner. */
export function loginAs(permissions: string[], extra: Record<string, unknown> = {}) {
  server.use(
    http.post(`${API_URL}/api/auth/refresh`, () => HttpResponse.json(tokens())),
    http.get(`${API_URL}/api/me`, () => HttpResponse.json(meResponse(permissions, extra))),
    http.get(`${API_URL}/api/notifications`, () =>
      HttpResponse.json({ items: [], page: 1, pageSize: 5, totalCount: 0, unreadCount: 0 }),
    ),
  );
}

/** Oturum yok: refresh 401. */
export function loggedOut() {
  server.use(
    http.post(`${API_URL}/api/auth/refresh`, () =>
      HttpResponse.json({ title: 'Yetkisiz', status: 401, code: 'unauthorized' }, { status: 401 }),
    ),
  );
}

export const problem = (status: number, code: string, extra: Record<string, unknown> = {}) =>
  HttpResponse.json({ title: 'Hata', status, code, ...extra }, { status });
