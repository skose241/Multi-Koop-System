export type ErrorKind = 'transient' | 'permanent' | 'unknown';

export interface ErrorInfo {
  kind: ErrorKind;
  /** Kullanıcıya gösterilen sade neden. */
  text: string;
}

const CONTACT = 'Muhasebeye söyleyin.';

/** Toplu yanıttaki kayıt hata kodunu sınıflandırır. Bilinmeyen kod KAYBOLMAZ: `unknown` -> sorunlu + "Tekrar gönder". */
export function classifyItemError(
  code: string | null | undefined,
  serverMessage?: string | null,
): ErrorInfo {
  switch (code) {
    case 'price_not_defined':
      return {
        kind: 'transient',
        text: 'Süt fiyatı henüz girilmemiş. Muhasebe fiyatı girince kayıt kendiliğinden gönderilir.',
      };
    case 'internal_error':
      return {
        kind: 'transient',
        text: 'Sunucuda geçici bir sorun var. Kayıt biraz sonra yeniden denenecek.',
      };
    case 'milk_backdate_limit':
      return {
        kind: 'permanent',
        text: `Bu günün kaydı artık girilemiyor, süre geçti. ${CONTACT}`,
      };
    case 'period_closed':
      return { kind: 'permanent', text: `Bu tarihin dönemi kapandı. ${CONTACT}` };
    case 'not_found':
      return { kind: 'permanent', text: `Hane sistemde bulunamadı. ${CONTACT}` };
    case 'conflict':
      return {
        kind: 'permanent',
        text: `${serverMessage ?? 'Kayıt kabul edilmedi.'} ${CONTACT}`.trim(),
      };
    case 'bad_request':
    case 'validation_failed':
      return {
        kind: 'permanent',
        text: `Girilen miktar ya da tarih kabul edilmedi. ${CONTACT}`,
      };
    default:
      return {
        kind: 'unknown',
        text: `Kayıt gönderilemedi${serverMessage ? `: ${serverMessage}` : '.'}`,
      };
  }
}

/**
 * Sunucunun bu kodları verdiği noktada aynı clientId'nin daha önce yazılıp yazılmadığına BAKILMIŞTIR (MilkRecorder.Record);
 * yani kayıt sunucuda kesin yoktur. Diğer kodlar (ör. internal_error, bad_request) bu kontrolden önce de dönebilir:
 * önceki denemesinin sonucu bilinmeyen satır "yazılı olabilir" kalmalıdır.
 */
const PROVES_NOT_WRITTEN = new Set([
  'price_not_defined',
  'milk_backdate_limit',
  'period_closed',
  'not_found',
  'conflict',
]);
export const provesNotWritten = (code: string | null | undefined): boolean =>
  !!code && PROVES_NOT_WRITTEN.has(code);

/** Tüm isteğin HTTP hatası: yeniden denenecek mi, sunucu isteği hiç işledi mi? */
export type HttpFailure =
  /** Ağ yok/zaman aşımı/5xx/429...: sunucu yazmış olabilir. Satırlar "gönderilmeye başlandı" kalır. */
  | { kind: 'retry'; maybeProcessed: true }
  /** 401/403: istek işlenmedi, oturum bekleniyor. */
  | { kind: 'auth'; maybeProcessed: false }
  /** 400/413/422: istek işlenmeden reddedildi; bozuk satırı ayıklamak için parça bölünür. */
  | { kind: 'rejected'; maybeProcessed: false };

export function classifyHttpFailure(status: number): HttpFailure {
  if (status === 401 || status === 403) return { kind: 'auth', maybeProcessed: false };
  if (status === 400 || status === 413 || status === 422) {
    return { kind: 'rejected', maybeProcessed: false };
  }
  return { kind: 'retry', maybeProcessed: true };
}

export const NETWORK_TEXT = 'İnternet yok ya da bağlantı zayıf. Bağlantı gelince gönderilecek.';
export const SERVER_TEXT = 'Sunucuya ulaşılamadı. Biraz sonra yeniden denenecek.';
