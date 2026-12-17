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

describe('describeError (Faz 3 süt hata kodları)', () => {
  it.each([
    [409, 'milk_record_exists', /zaten bir süt kaydı var/],
    [409, 'client_id_conflict', /gönderim kimliği/],
    [409, 'price_not_defined', /fiyatı tanımlı olmadığı/],
    [503, 'device_unavailable', /Değeri elle girin/],
    [409, 'milk_record_immutable', /değiştirilemez/],
    [403, 'milk_backdate_limit', /geriye dönük kayıt sınırı/],
    [409, 'period_closed', /dönem kapalı/],
  ])('%i %s anlaşılır Türkçe mesaja çevrilir', (status, code, pattern) => {
    const error = new ApiError({ status, code: code as never, detail: 'sunucu metni' });
    expect(describeError(error)).toMatch(pattern);
  });

  it('409 yanıtındaki existingRecord ApiError üzerinde taşınır', () => {
    const error = ApiError.fromProblem(409, {
      status: 409,
      title: 'x',
      code: 'milk_record_exists',
      existingRecord: { id: 'r-1', kg: 12.5 },
    });
    expect(error.existingRecord?.id).toBe('r-1');
  });
});

describe('describeError (Faz 4 veteriner hata kodları)', () => {
  it.each([
    [409, 'vet_payment_exceeds_balance', /Fazla ödeme/],
    [409, 'vet_record_has_payments', /önce ilgili ödemeyi iptal edin/],
    [409, 'vet_cancelled', /İptal edilmiş/],
    [409, 'vet_history_immutable', /değiştirilemez ve silinemez/],
    [409, 'client_id_conflict', /gönderim kimliği/],
  ])('%i %s anlaşılır Türkçe mesaja çevrilir', (status, code, pattern) => {
    const error = new ApiError({ status, code: code as never, detail: 'sunucu metni' });
    expect(describeError(error)).toMatch(pattern);
  });
});

describe('describeError (Faz 6 alışveriş, avans, kasa hata kodları)', () => {
  const err = (code: string, status = 409) =>
    new ApiError({ status, code: code as never, detail: 'sunucu metni' });

  it.each([
    ['receipt_no_exists', /aynı fiş numarasıyla/],
    ['shop_backdate_limit', /en fazla 2 gün öncesine/],
    ['advance_open_exists', /zaten açık/],
    ['advance_invalid_state', /durumu değişmiş/],
    ['advance_expired', /süresi dolmuş/],
    ['cash_day_not_open', /Açık kasa günü yok/],
    ['cash_day_stale', /Önceki kasa günü kapanmamış; önce o günü kapatın/],
    ['cash_insufficient', /Kasada görünen nakit yetersiz/],
    ['cash_day_already_open', /Zaten açık bir kasa günü/],
    ['cash_immutable', /Kapanan kasa günü/],
  ])('%s anlaşılır Türkçe mesaja çevrilir', (code, pattern) => {
    expect(describeError(err(code))).toMatch(pattern);
  });
});

describe('describeError (Faz 8 rezervasyon hata kodları)', () => {
  it.each([
    ['reservation_conflict', /Çakışma hiçbir yolla aşılamaz/],
    ['operator_conflict', /operatörün bu saatte başka bir işi var/],
    ['reservation_invalid_state', /durumu değişmiş/],
    ['reservation_expired', /süresi düştü/],
    ['reservation_cancel_window', /iptal edilemez/],
    ['water_unavailable', /havuzunda şu an su yok/],
    ['resource_inactive', /kullanıma kapalı/],
    ['operator_required', /operatör seçilmelidir/],
    ['reservation_not_started', /henüz başlamadı/],
  ])('%s anlaşılır Türkçe mesaja çevrilir', (code, pattern) => {
    expect(describeError(new ApiError({ status: 409, code: code as never }))).toMatch(pattern);
  });

  it.each([
    ['reservation_max_duration', /üst sınırı aşıyor/],
    ['reservation_min_gap', /en az süre/],
    ['reservation_open_limit', /açık talep sayısı/],
    ['reservation_invalid_time', /yarım saat adımıyla/],
    ['reservation_invalid_usage', /yarım saat adımıyla/],
  ])('%s: sunucu metni yoksa varsayılan, varsa sunucu metni gösterilir', (code, pattern) => {
    expect(describeError(new ApiError({ status: 409, code: code as never }))).toMatch(pattern);
    expect(describeError(new ApiError({ status: 409, code: code as never, detail: 'X' }))).toBe(
      'X',
    );
  });
});
