import { ApiConfigError, DEV_DEFAULT_API_URL, resolveApiBaseUrl } from './config';

describe('resolveApiBaseUrl', () => {
  it('geliştirmede değişken yoksa localhost:5080 kullanır', () => {
    expect(resolveApiBaseUrl(undefined, true)).toBe(DEV_DEFAULT_API_URL);
    expect(resolveApiBaseUrl('  ', true)).toBe('http://localhost:5080');
  });

  it('geliştirmede verilen http adresi kabul edilir, sondaki / atılır', () => {
    expect(resolveApiBaseUrl('http://10.0.2.2:5080/', true)).toBe('http://10.0.2.2:5080');
  });

  it('üretimde değişken zorunludur', () => {
    expect(() => resolveApiBaseUrl(undefined, false)).toThrow(ApiConfigError);
    expect(() => resolveApiBaseUrl('', false)).toThrow(/zorunlu/);
  });

  it('üretimde http adresi reddedilir', () => {
    expect(() => resolveApiBaseUrl('http://api.ornek.test', false)).toThrow(/https/);
  });

  it('üretimde https adresi kabul edilir', () => {
    expect(resolveApiBaseUrl('https://api.ornek.test//', false)).toBe('https://api.ornek.test');
  });

  it('geçersiz adres her ortamda reddedilir', () => {
    expect(() => resolveApiBaseUrl('api.ornek.test', true)).toThrow(ApiConfigError);
    expect(() => resolveApiBaseUrl('ftp://x', true)).toThrow(ApiConfigError);
  });
});
