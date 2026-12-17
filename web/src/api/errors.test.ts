import { http, HttpResponse } from 'msw';
import { server, API_URL } from '../test/server';
import { apiFetch } from './client';
import { ApiError } from './errors';

describe('ApiError', () => {
  it('ProblemDetails alanlarını ve doğrulama hatalarını dönüştürür', () => {
    const err = ApiError.fromProblem(400, {
      title: 'Doğrulama hatası',
      status: 400,
      detail: 'Geçersiz istek',
      code: 'validation_failed',
      errors: { tcNo: ['Zorunlu'], phone: 'Geçersiz' },
    });
    expect(err).toBeInstanceOf(ApiError);
    expect(err.status).toBe(400);
    expect(err.code).toBe('validation_failed');
    expect(err.message).toBe('Geçersiz istek');
    expect(err.fieldErrors).toEqual({ tcNo: ['Zorunlu'], phone: ['Geçersiz'] });
  });

  it('rezervasyon sınır ihlalinde canOverride ve hangi sınırın aşıldığı okunur', () => {
    const err = ApiError.fromProblem(409, {
      title: 'Hata',
      status: 409,
      code: 'reservation_min_gap',
      canOverride: true,
      maxDuration: false,
      minGap: true,
      openLimit: false,
    });
    expect(err.canOverride).toBe(true);
    expect(err.minGap).toBe(true);
    expect(err.maxDuration).toBe(false);
    expect(ApiError.fromProblem(409, { code: 'reservation_conflict' }).canOverride).toBeUndefined();
  });

  it('gövdesiz yanıttan da hata üretir', () => {
    const err = ApiError.fromProblem(502, undefined);
    expect(err.status).toBe(502);
    expect(err.fieldErrors).toEqual({});
  });
});

describe('apiFetch', () => {
  it('başarılı yanıtta data/status döner', async () => {
    server.use(http.get(`${API_URL}/api/x`, () => HttpResponse.json({ a: 1 })));
    const res = await apiFetch<{ data: { a: number }; status: number }>('/api/x');
    expect(res.data.a).toBe(1);
    expect(res.status).toBe(200);
  });

  it('4xx ProblemDetails yanıtını ApiError olarak fırlatır', async () => {
    server.use(
      http.get(`${API_URL}/api/x`, () =>
        HttpResponse.json({ title: 'Yok', status: 404, code: 'not_found' }, { status: 404 }),
      ),
    );
    await expect(apiFetch('/api/x')).rejects.toMatchObject({ status: 404, code: 'not_found' });
  });

  it('ağ hatasını status 0 ApiError yapar', async () => {
    server.use(http.get(`${API_URL}/api/x`, () => HttpResponse.error()));
    const err = await apiFetch('/api/x').catch((e: unknown) => e);
    expect(err).toBeInstanceOf(ApiError);
    expect((err as ApiError).isNetworkError).toBe(true);
  });
});
