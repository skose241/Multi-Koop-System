import { balanceLabel, deductionMoney, signedMoney, signedMoneyText } from './BalanceText';
import { BALANCE_WORD, balanceKind } from '../lib/labels';

describe('borç / alacak', () => {
  it('pozitif = alacak, negatif = borç, sıfır = bakiye yok (yazıyla)', () => {
    expect(BALANCE_WORD[balanceKind('10.5')]).toBe('Alacağınız var');
    expect(BALANCE_WORD[balanceKind(-0.01)]).toBe('Borcunuz var');
    expect(BALANCE_WORD[balanceKind('0.00')]).toBe('Bakiye yok');
    expect(BALANCE_WORD[balanceKind(null)]).toBe('Bakiye yok');
  });

  it('işaretli tutar ve yazılı hâli', () => {
    expect(signedMoney('1234.5')).toBe('+1.234,50 ₺');
    expect(signedMoney(-5)).toBe('-5,00 ₺');
    expect(signedMoney(0)).toBe('0,00 ₺');
    expect(signedMoneyText(-5)).toBe('-5,00 ₺ (borç)');
    expect(signedMoneyText(5)).toBe('+5,00 ₺ (alacak)');
  });

  it('sıfıra yuvarlanan tutar işaretsiz yazılır: "-0,00 ₺" / "+0,00 ₺" olmaz', () => {
    expect(signedMoney(-0.004)).toBe('0,00 ₺');
    expect(signedMoney(0.004)).toBe('0,00 ₺');
    expect(signedMoney(-0)).toBe('0,00 ₺');
    expect(signedMoneyText(-0.004)).toBe('0,00 ₺');
  });

  it('sabit işaretli tutar: sunucu değeri negatif gelse de işaret ikilenmez ("--50,00 ₺" olmaz)', () => {
    expect(deductionMoney('50.00')).toBe('-50,00 ₺');
    // Kapalı dönemdeki kesintinin düzeltmesi: net değer negatif, hanenin lehine.
    expect(deductionMoney('-50.00')).toBe('+50,00 ₺');
    expect(deductionMoney('0.00')).toBe('0,00 ₺');
    expect(deductionMoney(0.001)).toBe('0,00 ₺');
    expect(deductionMoney(null)).toBe('-');
  });

  it('ekran okuyucu etiketi', () => {
    expect(balanceLabel('12.5')).toBe('Alacağınız var: 12,50 ₺');
    expect(balanceLabel(-3)).toBe('Borcunuz var: 3,00 ₺');
    expect(balanceLabel(0)).toBe('Bakiye yok');
  });
});
