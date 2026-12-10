import { changePinSchema, loginSchema, otpRequestSchema, otpVerifySchema } from './schemas';

const messages = (r: { success: boolean; error?: { issues: { message: string }[] } }) =>
  r.error?.issues.map((i) => i.message) ?? [];

describe('PIN ve form doğrulaması', () => {
  it('geçerli girişi kabul eder', () => {
    expect(loginSchema.safeParse({ nationalId: '10000000146', pin: '482913' }).success).toBe(true);
  });

  it('PIN 6 haneli rakam olmalıdır', () => {
    for (const pin of ['12345', '1234567', '12a456', '']) {
      expect(loginSchema.safeParse({ nationalId: '10000000146', pin }).success).toBe(false);
    }
  });

  it('TC 11 haneli olmalıdır', () => {
    expect(messages(loginSchema.safeParse({ nationalId: '123', pin: '482913' }))).toContain(
      'TC kimlik no 11 haneli olmalıdır.',
    );
  });

  it('telefon biçimi kontrol edilir', () => {
    expect(
      otpRequestSchema.safeParse({ nationalId: '10000000146', phone: '0555 000 00 00' }).success,
    ).toBe(true);
    expect(otpRequestSchema.safeParse({ nationalId: '10000000146', phone: 'abc' }).success).toBe(
      false,
    );
  });

  it('OTP: kod 6 haneli, PIN tekrarı eşleşmeli', () => {
    const ok = { code: '123456', newPin: '482913', confirmPin: '482913' };
    expect(otpVerifySchema.safeParse(ok).success).toBe(true);
    expect(otpVerifySchema.safeParse({ ...ok, code: '123' }).success).toBe(false);
    expect(messages(otpVerifySchema.safeParse({ ...ok, confirmPin: '000000' }))).toContain(
      "PIN'ler eşleşmiyor.",
    );
  });

  it('PIN değiştirme: yeni PIN eskisinden farklı olmalı', () => {
    const r = changePinSchema.safeParse({
      currentPin: '482913',
      newPin: '482913',
      confirmPin: '482913',
    });
    expect(messages(r)).toContain('Yeni PIN eskisinden farklı olmalıdır.');
  });
});
