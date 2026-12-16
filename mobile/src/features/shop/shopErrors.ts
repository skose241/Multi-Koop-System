import { ApiError } from '../../api/errors';
import { describeError } from '../../lib/errorMessages';

/** Veresiye hataları: sunucunun hata koduna göre sade Türkçe metin. Kod ya da izin adı gösterilmez. */
export function describeShopError(error: unknown): string {
  if (error instanceof ApiError) {
    switch (error.code) {
      case 'receipt_no_exists':
        return 'Bu fiş numarası bu hanede zaten girilmiş. "Bugünkü satışlarım"dan kontrol edin; aynı fiş ikinci kez girilemez.';
      case 'shop_backdate_limit':
        return 'Veresiye en çok 2 gün öncesine kadar girilebilir. Daha eski tarih için muhasebeye başvurun.';
      case 'period_closed':
        return 'Bu tarihin dönemi kapanmış; satış girilemez. Muhasebeye başvurun.';
      case 'client_id_conflict':
        return 'Bu kayıt kimliği başka bir satışta kullanılmış. Formu yeniden doldurup tekrar deneyin.';
    }
  }
  return describeError(error, 'İşlem tamamlanamadı.');
}
