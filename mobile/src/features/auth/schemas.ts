import { z } from 'zod';
import {
  ChangePinBody,
  LoginBody,
  RequestOtpBody,
  VerifyOtpAndSetPinBody,
} from '../../api/generated/zod/giriş/giriş.zod';

// Form şemaları, Orval'ın ürettiği istek şemalarını genişletir (alan adları değişirse derleme hatası verir).
// Asıl doğrulama sunucudadır (kolay PIN'ler, TC/telefon parçaları orada reddedilir); buradakiler hızlı ipucudur.

const nationalId = z
  .string()
  .min(1, 'TC kimlik no zorunludur.')
  .regex(/^\d{11}$/, 'TC kimlik no 11 haneli olmalıdır.');

const pin = z
  .string()
  .min(1, 'PIN zorunludur.')
  .regex(/^\d{6}$/, 'PIN 6 haneli ve yalnızca rakamlardan oluşmalıdır.');

const pinRepeat = z.string().min(1, 'PIN tekrarı zorunludur.');

export const loginSchema = LoginBody.pick({ nationalId: true, pin: true }).extend({
  nationalId,
  pin,
});
export type LoginValues = z.infer<typeof loginSchema>;

export const otpRequestSchema = RequestOtpBody.extend({
  nationalId,
  phone: z
    .string()
    .min(1, 'Telefon zorunludur.')
    .regex(/^[+\d\s()-]{10,17}$/, 'Geçerli bir telefon numarası girin.'),
});
export type OtpRequestValues = z.infer<typeof otpRequestSchema>;

export const otpVerifySchema = VerifyOtpAndSetPinBody.pick({ code: true, newPin: true })
  .extend({
    code: z
      .string()
      .min(1, 'Kod zorunludur.')
      .regex(/^\d{6}$/, 'Kod 6 haneli olmalıdır.'),
    newPin: pin,
    confirmPin: pinRepeat,
  })
  .refine((v) => v.newPin === v.confirmPin, {
    path: ['confirmPin'],
    message: "PIN'ler eşleşmiyor.",
  });
export type OtpVerifyValues = z.infer<typeof otpVerifySchema>;

export const changePinSchema = ChangePinBody.pick({ currentPin: true, newPin: true })
  .extend({ currentPin: pin, newPin: pin, confirmPin: pinRepeat })
  .refine((v) => v.newPin === v.confirmPin, {
    path: ['confirmPin'],
    message: "PIN'ler eşleşmiyor.",
  })
  .refine((v) => v.newPin !== v.currentPin, {
    path: ['newPin'],
    message: 'Yeni PIN eskisinden farklı olmalıdır.',
  });
export type ChangePinValues = z.infer<typeof changePinSchema>;
