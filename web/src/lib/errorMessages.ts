import { ApiError } from '../api/errors';

/** Bir sunucu hatasını kullanıcıya gösterilecek Türkçe metne çevirir. Sunucunun Türkçe `detail`'i varsa öncelikli. */
export function describeError(error: unknown, fallback = 'İşlem tamamlanamadı.'): string {
  if (!(error instanceof ApiError)) return fallback;
  if (error.isNetworkError) {
    return 'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edip tekrar deneyin.';
  }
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
