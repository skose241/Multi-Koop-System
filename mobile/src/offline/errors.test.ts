import { classifyHttpFailure, classifyItemError } from './errors';

describe('hata sınıflandırma', () => {
  it('geçici: fiyat yok, internal_error', () => {
    expect(classifyItemError('price_not_defined').kind).toBe('transient');
    expect(classifyItemError('internal_error').kind).toBe('transient');
  });

  it('kalıcı: geri tarih, dönem kapalı, hane yok/pasif, geçersiz miktar; muhasebe yönlendirmesi var', () => {
    for (const code of [
      'milk_backdate_limit',
      'period_closed',
      'not_found',
      'conflict',
      'bad_request',
    ]) {
      const info = classifyItemError(code, 'Hane pasif; süt kaydı girilemez.');
      expect(info.kind).toBe('permanent');
      expect(info.text).toContain('Muhasebeye söyleyin');
    }
    expect(classifyItemError('conflict', 'Hane pasif; süt kaydı girilemez.').text).toContain(
      'Hane pasif',
    );
  });

  it('bilinmeyen kod ve kodsuz hata KAYBOLMAZ: unknown', () => {
    expect(classifyItemError('yeni_bir_kod').kind).toBe('unknown');
    expect(classifyItemError(null).kind).toBe('unknown');
    expect(classifyItemError(undefined, 'Garip').text).toContain('Garip');
  });

  it('HTTP: 401/403 işlenmedi, 400/413/422 işlenmedi+bölünür, ağ/5xx/429 belirsiz', () => {
    expect(classifyHttpFailure(401).kind).toBe('auth');
    expect(classifyHttpFailure(403).kind).toBe('auth');
    for (const s of [400, 413, 422]) expect(classifyHttpFailure(s).kind).toBe('rejected');
    for (const s of [0, 500, 502, 503, 504, 429, 408, 404]) {
      expect(classifyHttpFailure(s)).toEqual({ kind: 'retry', maybeProcessed: true });
    }
  });
});
