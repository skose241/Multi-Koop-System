import { lastPayableDayLabel, lastPayableDayText } from '../advance/advanceDates';
import { amountToCents, amountToInputText, differenceKind, previewDifference } from './cashMath';

describe('kasa fark önizlemesi', () => {
  it('sayılan - beklenen kuruş hassasiyetiyle hesaplanır (ondalık kayması yok)', () => {
    expect(previewDifference('1000.10', '1000.20')?.cents).toBe(-10n);
    expect(previewDifference('0.30', 0.1 + 0.2)?.cents).toBe(0n);
    expect(previewDifference('1250.5', '1250.00')?.amount).toBe(0.5);
    expect(previewDifference('999.99', '1000.00')?.amount).toBe(-0.01);
  });

  it('geçersiz giriş için null', () => {
    expect(previewDifference('abc', '10.00')).toBeNull();
  });

  it('fark türü: negatif eksik, pozitif fazla, sıfır fark yok', () => {
    expect(differenceKind('-5.00')).toBe('short');
    expect(differenceKind('5.00')).toBe('over');
    expect(differenceKind('0.00')).toBe('none');
    expect(differenceKind(null)).toBe('none');
  });

  it('sunucu tutarı giriş metnine çevrilir', () => {
    expect(amountToInputText('1250.5')).toBe('1.250,50');
    expect(amountToInputText(1000)).toBe('1.000,00');
    expect(amountToInputText(null)).toBe('');
    expect(amountToCents('12.345')).toBeNull();
  });
});

describe('avans son ödeme günü', () => {
  it('expiresAt günün sonudur; son ödeme günü bir önceki takvim günüdür', () => {
    // 20.12.2026 00:00 Türkiye = 19.12.2026 21:00 UTC -> son gün 19.12.2026
    expect(lastPayableDayText('2026-12-19T21:00:00Z')).toBe('19.12.2026');
    expect(lastPayableDayLabel('2026-12-19T21:00:00Z')).toBe('19.12.2026 gün sonuna kadar');
    expect(lastPayableDayLabel(null)).toBeNull();
  });
});
