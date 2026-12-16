import { ApiError } from '../../api/errors';
import { describeError } from '../../lib/errorMessages';

export const WEB_CASH_HINT = 'Kasa işlemleri web panelinden yapılır.';

/** Avans ve kasa hataları: sunucunun hata koduna göre sade Türkçe metin. Kod ya da izin adı gösterilmez. */
export function describeAdvanceError(error: unknown): string {
  if (error instanceof ApiError) {
    switch (error.code) {
      case 'advance_open_exists':
        return 'Zaten açık bir avans talebiniz var. Önce o sonuçlanmalı ya da iptal edilmeli.';
      case 'advance_invalid_state':
        return 'Bu avansın durumu değişmiş (ödenmiş, iptal edilmiş ya da süresi dolmuş olabilir). Liste yenilendi.';
      case 'advance_expired':
        return 'Bu avansın ödeme süresi doldu; ödenemez. Çiftçi yeniden talep etmelidir.';
      case 'cash_day_not_open':
        return `Kasa günü açık değil; avans ödenemez. Önce kasa gününü açın. ${WEB_CASH_HINT}`;
      case 'cash_day_stale':
        return `Açık kasa günü bugüne ait değil. Önce önceki günü kapatıp bugünü açın. ${WEB_CASH_HINT}`;
      case 'cash_insufficient':
        return `Kasadaki nakit bu avans için yetmiyor. Önce kasaya giriş hareketi yapın. ${WEB_CASH_HINT}`;
      case 'client_id_conflict':
        return 'Bu işlem kimliği başka bir işlemde kullanılmış. Tekrar deneyin.';
    }
  }
  return describeError(error, 'İşlem tamamlanamadı.');
}

/** Ağ hatası ya da ara sunucu/gövdesiz 5xx: istek sunucuya ulaşmış olabilir, sonuç belirsizdir. */
export const isUncertain = (error: unknown) =>
  error instanceof ApiError && error.isOutcomeUncertain;

/** Bu hatalardan sonra kasa ve avans listeleri sunucuyla ayrışmış olabilir: yenilenir. */
export function isStateError(error: unknown): boolean {
  return (
    error instanceof ApiError &&
    (error.status === 409 ||
      error.code === 'cash_day_not_open' ||
      error.code === 'cash_day_stale' ||
      error.code === 'cash_insufficient')
  );
}

/** Sunucu bu istemci kimliğini başka veriyle tanıyor: aynı kimlikle tekrar denemek sonuç vermez, yenisi gerekir. */
export const isClientIdConflict = (error: unknown) =>
  error instanceof ApiError && error.code === 'client_id_conflict';
