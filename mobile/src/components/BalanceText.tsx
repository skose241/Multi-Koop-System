import { View } from 'react-native';
import { Text } from 'react-native-paper';
import { BALANCE_HINT, BALANCE_WORD, balanceKind } from '../lib/labels';
import { formatMoney } from '../lib/format';

const COLOR = { credit: '#1B5E20', debit: '#B00020', zero: '#424242' } as const;

/** Bakiyenin ekran okuyucu metni: `Alacağınız var: 1.234,50 ₺` / `Borcunuz var: …` / `Bakiye yok`. */
export function balanceLabel(value: number | string | null | undefined): string {
  const kind = balanceKind(value);
  return kind === 'zero'
    ? BALANCE_WORD[kind]
    : `${BALANCE_WORD[kind]}: ${formatMoney(Math.abs(Number(value)))}`;
}

/**
 * Bakiye: tutar (işaretsiz) + AÇIK YAZI ("Alacağınız var" / "Borcunuz var"); renk yalnızca destekleyicidir.
 * Pozitif = hane alacaklı (kooperatif haneye borçlu), negatif = hane borçlu.
 */
export function BalanceText({
  value,
  size = 'large',
}: {
  value: number | string | null | undefined;
  size?: 'large' | 'normal';
}) {
  const kind = balanceKind(value);
  const amount = Math.abs(Number(value));
  return (
    <View accessible accessibilityLabel={balanceLabel(value)}>
      {kind !== 'zero' && (
        <Text
          variant={size === 'large' ? 'headlineSmall' : 'titleMedium'}
          style={{ color: COLOR[kind], fontWeight: '700' }}
        >
          {formatMoney(amount)}
        </Text>
      )}
      <Text variant="bodyLarge" style={{ color: COLOR[kind], fontWeight: '700' }}>
        {BALANCE_WORD[kind]}
      </Text>
      {BALANCE_HINT[kind] !== '' && <Text variant="bodyMedium">{BALANCE_HINT[kind]}</Text>}
    </View>
  );
}

/** İşaretli tutar: `+1.234,50 ₺` / `-1.234,50 ₺` (sıfır işaretsiz). */
export function signedMoney(value: number | string | null | undefined): string {
  const n = value === null || value === undefined || value === '' ? NaN : Number(value);
  if (!Number.isFinite(n)) return '-';
  const abs = formatMoney(Math.abs(n));
  // Yuvarlanınca sıfır olan tutar işaretsiz yazılır ("-0,00 ₺" olmaz).
  if (abs === formatMoney(0)) return abs;
  return `${n > 0 ? '+' : '-'}${abs}`;
}

/**
 * Bakiyeyi AZALTAN kalemin (kesinti, ödeme) bakiyeye etkisi: 50 → `-50,00 ₺`. Sunucu değeri negatif olabilir: kapalı
 * dönemdeki bir kesintinin ters kaydı şimdiki döneme yazılır ve hanenin lehinedir; -50 → `+50,00 ₺`.
 */
export function deductionMoney(value: number | string | null | undefined): string {
  if (value === null || value === undefined || value === '') return signedMoney(null);
  return signedMoney(-Number(value));
}

/** Kalem tutarı yazıyla: `+1.234,50 ₺ (alacak)` / `-1.234,50 ₺ (borç)`. İşaret ve yazı birlikte. */
export function signedMoneyText(value: number | string | null | undefined): string {
  const text = signedMoney(value);
  if (text.startsWith('+')) return `${text} (alacak)`;
  if (text.startsWith('-') && text.length > 1) return `${text} (borç)`;
  return text;
}
