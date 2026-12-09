import { ApiError } from '../api/errors';
import { describeError } from './errorMessages';

describe('describeError (Faz 2 hata kodları)', () => {
  const err = (code: string, detail = 'sunucu metni') =>
    new ApiError({ status: 409, code: code as never, detail });

  it('stale_settlement_draft ve period_closed ayrı mesajlar verir', () => {
    expect(describeError(err('stale_settlement_draft'))).toMatch(/yeniden hazırlayın/);
    expect(describeError(err('period_closed'))).toMatch(/dönem kapalı/);
  });

  it.each([
    ['ledger_immutable', /ters kayıt/],
    ['settlement_locked', /Onaylanmış hakediş/],
    ['price_history_immutable', /Fiyat geçmişi/],
    ['period_immutable', /Kapanmış dönem/],
  ])('%s anlaşılır Türkçe mesaja çevrilir', (code, pattern) => {
    expect(describeError(err(code))).toMatch(pattern);
  });

  it('diğer 409 hatalarında sunucu metni korunur', () => {
    expect(describeError(err('conflict'))).toBe('sunucu metni');
  });
});
