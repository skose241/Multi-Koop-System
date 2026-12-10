import { ApiError } from '../../api/errors';
import { describeError } from '../../lib/errorMessages';

export interface AuthErrorInfo {
  message: string;
  /** Hatalı PIN / belirsiz kimlik: kullanıcıya "PIN'imi unuttum" yolu önerilir. */
  suggestForgotPin?: boolean;
  /** Sunucudan gelen alan hataları. */
  newPinError?: string;
  currentPinError?: string;
}

/** Belirteçler telefonun güvenli deposuna yazılamadığında fırlatılır. */
export class SessionStorageError extends Error {
  constructor() {
    super('Oturum bilgisi telefona kaydedilemedi.');
    this.name = 'SessionStorageError';
  }
}

/** Giriş/OTP/PIN uçlarının hata kodlarını Türkçe mesaja çevirir (web ile aynı kodlar ve metinler). */
export function describeAuthError(
  error: unknown,
  context: 'login' | 'otp-request' | 'otp-verify' | 'change-pin',
): AuthErrorInfo {
  if (error instanceof SessionStorageError) {
    return { message: 'Oturum bu telefona kaydedilemedi. Lütfen tekrar deneyin.' };
  }
  if (!(error instanceof ApiError)) return { message: 'Beklenmeyen bir hata oluştu.' };
  if (error.isNetworkError) return { message: describeError(error) };

  switch (error.code) {
    case 'unauthorized':
      if (context === 'change-pin') {
        return { message: 'Oturumunuzun süresi dolmuş olabilir. Lütfen yeniden giriş yapın.' };
      }
      return {
        message:
          'TC kimlik no veya PIN hatalı. Birkaç kez yanlış denerseniz hesabınız geçici olarak kilitlenebilir.',
        suggestForgotPin: true,
      };
    case 'too_many_attempts':
      return {
        message:
          error.detail ??
          'Çok fazla hatalı deneme yapıldı. Bir süre sonra tekrar deneyin ya da "PIN\'imi unuttum" ile yeni PIN belirleyin.',
        suggestForgotPin: context === 'login',
      };
    case 'too_many_requests':
      return {
        message: 'Çok fazla istek gönderildi. Lütfen birkaç dakika bekleyip tekrar deneyin.',
      };
    case 'invalid_otp':
      return {
        message: 'Doğrulama kodu hatalı veya süresi dolmuş. Yeni bir kod isteyebilirsiniz.',
      };
    case 'validation_failed': {
      const newPin = error.fieldErrors['newPin']?.[0];
      const currentPin = error.fieldErrors['currentPin']?.[0];
      if (currentPin || newPin) {
        return {
          message: currentPin ?? newPin ?? '',
          currentPinError: currentPin,
          newPinError: newPin,
        };
      }
      return { message: describeError(error, 'Girilen bilgiler geçersiz.') };
    }
    default:
      return { message: describeError(error) };
  }
}
