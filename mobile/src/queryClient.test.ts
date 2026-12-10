import { ApiError } from './api/errors';
import { shouldRetryQuery } from './queryClient';

const err = (status: number) => new ApiError({ status });

describe('sorgu yeniden deneme kuralı', () => {
  it('ağ hatası / zaman aşımı (status 0) hiç tekrar denenmez', () => {
    expect(shouldRetryQuery(0, err(0))).toBe(false);
  });
  it('4xx tekrar denenmez', () => {
    expect(shouldRetryQuery(0, err(404))).toBe(false);
    expect(shouldRetryQuery(0, err(429))).toBe(false);
  });
  it('5xx en çok 1 kez denenir', () => {
    expect(shouldRetryQuery(0, err(500))).toBe(true);
    expect(shouldRetryQuery(1, err(503))).toBe(false);
  });
  it('bilinmeyen hata da en çok 1 kez denenir', () => {
    expect(shouldRetryQuery(0, new Error('x'))).toBe(true);
    expect(shouldRetryQuery(1, new Error('x'))).toBe(false);
  });
});
