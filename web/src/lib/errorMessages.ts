import { ApiError } from '../api/errors';

/** Bir sunucu hatasını kullanıcıya gösterilecek Türkçe metne çevirir. Sunucunun Türkçe `detail`'i varsa öncelikli. */
export function describeError(error: unknown, fallback = 'İşlem tamamlanamadı.'): string {
  if (!(error instanceof ApiError)) return fallback;
  if (error.isNetworkError) {
    return 'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edip tekrar deneyin.';
  }
  const byCode = describeByCode(error);
  if (byCode) return byCode;
  switch (error.status) {
    case 403:
      return error.detail ?? 'Bu işlem için yetkiniz yok.';
    case 404:
      return error.detail ?? 'Kayıt bulunamadı.';
    case 409:
      return error.detail ?? 'Kayıt başka bir işlemle çakışıyor. Sayfayı yenileyip tekrar deneyin.';
    case 429:
      return error.detail ?? 'Çok fazla istek gönderildi. Lütfen biraz bekleyip tekrar deneyin.';
  }
  if (error.status >= 500)
    return 'Sunucu bir hata ile karşılaştı. Lütfen daha sonra tekrar deneyin.';
  const fields = Object.values(error.fieldErrors).flat();
  return error.detail ?? (fields.length > 0 ? fields.join(' ') : (error.title ?? fallback));
}

export function isForbidden(error: unknown): boolean {
  return error instanceof ApiError && error.status === 403;
}

/** Cari hesap / hakediş / fiyat / süt / veteriner modüllerinin hata kodları; sabit, anlaşılır Türkçe mesajlar. */
function describeByCode(error: ApiError): string | undefined {
  switch (error.code) {
    case 'stale_settlement_draft':
      return 'Taslak güncel değil; taslak gördüğünüzden sonra yeniden hazırlanmış ya da defterde değişiklik olmuş. Taslağı yeniden hazırlayın.';
    case 'period_closed':
      return 'Bu dönem kapalı (kilitli); kapanmış döneme kayıt eklenemez ve işlem yapılamaz.';
    case 'ledger_immutable':
      return 'Cari hesap kayıtları değiştirilemez ve silinemez. Düzeltme için ters kayıt girin.';
    case 'settlement_locked':
      return 'Onaylanmış hakediş değiştirilemez.';
    case 'price_history_immutable':
      return 'Fiyat geçmişi değiştirilemez. Yalnızca henüz yürürlüğe girmemiş bir fiyat iptal edilebilir.';
    case 'period_immutable':
      return 'Kapanmış dönem yeniden açılamaz, tarihleri değiştirilemez ve silinemez.';
    case 'milk_record_exists':
      return 'Bu hane için bu günün bu sağımında zaten bir süt kaydı var. Mevcut kaydı açıp gerekirse düzeltin.';
    case 'client_id_conflict':
      return 'Bu gönderim kimliği başka bir kayıtla kullanılmış (önceki deneme kaydedilmiş olabilir). Listeyi kontrol edin; gerekiyorsa sayfayı yenileyip baştan girin.';
    case 'price_not_defined':
      return 'Süt fiyatı tanımlı olmadığı için kayıt yapılamadı. Muhasebeye bildirin; fiyat girildikten sonra aynı kaydı tekrar gönderebilirsiniz.';
    case 'device_unavailable':
      return 'Ölçüm cihazına ulaşılamıyor. Değeri elle girin.';
    case 'milk_record_immutable':
      return 'Okunan süt değeri değiştirilemez ve kayıt silinemez. Değeri düzeltmek için "Düzelt" işlemini kullanın.';
    case 'milk_backdate_limit':
      return 'Bu tarih geriye dönük kayıt sınırını aşıyor. Daha eski tarihli kaydı yalnızca muhasebe girebilir.';
    case 'vet_payment_exceeds_balance':
      return 'Ödeme tutarı müşterinin açık borcunun üzerinde. Fazla ödeme (alacak bakiyesi) kabul edilmez; tutarı açık borca eşitleyin ya da düşürün.';
    case 'vet_record_has_payments':
      return 'Bu işleme ödeme dağıtılmış. Tutar ödenen tutarın altına düşürülemez ve ödemesi olan işlem iptal edilemez; önce ilgili ödemeyi iptal edin.';
    case 'vet_cancelled':
      return 'İptal edilmiş işlem ya da ödeme üzerinde değişiklik yapılamaz.';
    case 'vet_history_immutable':
      return 'Veteriner geçmişi (fiyat sürümleri, ödeme dağıtımları, düzeltme geçmişi) değiştirilemez ve silinemez.';
    case 'receipt_no_exists':
      return 'Bu hanede aynı fiş numarasıyla bir veresiye satış zaten var. Fiş numarasını kontrol edin; mükerrer girişse mevcut satışı listeden bulun.';
    case 'shop_backdate_limit':
      return 'Veresiye satış en fazla 2 gün öncesine kadar girilebilir; daha eski tarih için muhasebeye başvurun (muhasebe, açık dönem içindeki herhangi bir tarihe girebilir).';
    case 'advance_open_exists':
      return 'Bu hanenin zaten açık (beklemede ya da onaylı) bir avans talebi var. Önce o sonuçlanmalı ya da iptal edilmeli.';
    case 'advance_invalid_state':
      return 'Avansın durumu değişmiş; bu işlem artık yapılamıyor. Sayfayı yenileyip güncel durumu görün.';
    case 'advance_expired':
      return 'Onaylı avansın ödeme süresi dolmuş; avans iptal oldu. Gerekirse yeni talep açılmalı.';
    case 'cash_day_not_open':
      return 'Açık kasa günü yok. Önce kasa gününü açın.';
    case 'cash_day_stale':
      return 'Önceki kasa günü kapanmamış; önce o günü kapatın.';
    case 'cash_insufficient':
      return 'Kasada görünen nakit yetersiz; önce kasaya giriş hareketi yapın.';
    case 'cash_day_already_open':
      return 'Zaten açık bir kasa günü var. Yeni gün açmadan önce onu kapatın.';
    case 'cash_immutable':
      return 'Kapanan kasa günü ve hareketleri değiştirilemez.';
    default:
      return undefined;
  }
}
