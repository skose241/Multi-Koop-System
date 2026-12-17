import { zodResolver } from '@hookform/resolvers/zod';
import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { StyleSheet, View } from 'react-native';
import { Text } from 'react-native-paper';
import { z } from 'zod';
import { useCreateCreditSale } from '../../api/generated/endpoints/alışveriş/alışveriş';
import type { CreditSaleDto } from '../../api/generated/model';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { FormTextField } from '../../components/FormTextField';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { OfflineNotice } from '../../components/OnlineGate';
import { Row } from '../../components/Section';
import { Screen } from '../../components/Screen';
import { useNotice } from '../../components/useNotice';
import { formatMoney } from '../../lib/format';
import { invalidateByPrefix } from '../../lib/invalidate';
import { SALE_LIMITS, parseMoneyInput } from '../../lib/money';
import { formatTurkeyDate } from '../../lib/turkeyTime';
import { pendingIds } from '../../lib/pendingIds';
import { useTurkeyToday } from '../../lib/useTurkeyToday';
import type { AppStackParamList } from '../../navigation/types';
import { useOffline } from '../../offline/OfflineContext';
import { LEDGER_PREFIX, SHOP_PREFIX } from '../advance/advanceQueries';
import { isClientIdConflict, isUncertain } from '../advance/advanceErrors';
import { useSubmitGuard } from '../auth/useSubmitGuard';
import { HouseholdPicker, type HouseholdChoice } from './HouseholdPicker';
import { normalizeReceiptNo, saleDateChoices } from './saleDates';
import { describeShopError } from './shopErrors';

type Props = NativeStackScreenProps<AppStackParamList, 'CreditSale'>;

const SCOPE = 'credit-sale';

const formSchema = z.object({
  amount: z.string().superRefine((value, ctx) => {
    const parsed = parseMoneyInput(value, SALE_LIMITS);
    if (!parsed.ok) ctx.addIssue({ code: 'custom', message: parsed.error });
  }),
  receiptNo: z
    .string()
    .trim()
    .min(1, 'Fiş no girin.')
    .max(50, 'Fiş no en fazla 50 karakter olabilir.'),
  description: z.string().max(300, 'Açıklama en fazla 300 karakter olabilir.'),
});
type FormValues = z.infer<typeof formSchema>;

/** Veresiye listesi: kasiyer ve cari hesabı görenler (sunucuda `Credit.Sale.Create` ya da `Ledger.View`). */
export const canListCreditSales = (has: (p: string) => boolean) =>
  has('Credit.Sale.Create') || has('Ledger.View');

export default function CreditSaleScreen({ navigation }: Props) {
  const { hasPermission } = useAuth();
  if (!hasPermission('Credit.Sale.Create') && !hasPermission('Credit.Sale.CreateAnyDate')) {
    return (
      <Screen>
        <Notice kind="info">Bu hesapla veresiye satış girilemez.</Notice>
      </Screen>
    );
  }
  return <SaleFlow navigation={navigation} />;
}

function SaleFlow({ navigation }: { navigation: Props['navigation'] }) {
  const { me, hasPermission } = useAuth();
  const userId = me?.userId ?? '';
  const client = useQueryClient();
  const { online } = useOffline();
  const today = useTurkeyToday();
  const create = useCreateCreditSale();
  const guard = useSubmitGuard();
  const [stage, setStage] = useState<'form' | 'summary'>('form');
  const [household, setHousehold] = useState<HouseholdChoice | null>(null);
  const [householdError, setHouseholdError] = useState<string | undefined>();
  // Satış günü MUTLAK gün olarak tutulur: gece yarısı geçse de seçim sessizce başka güne kaymaz.
  const [selectedDay, setSelectedDay] = useState(today);
  // "Devam"a basılınca sabitlenen gün; özet ve gönderim bunu kullanır.
  const [pinnedDay, setPinnedDay] = useState<string | null>(null);
  const [error, setError, tick] = useNotice<string>();
  const [done, setDone] = useState<{ sale: CreditSaleDto; alreadyExisted: boolean } | null>(null);
  const { control, handleSubmit, getValues, reset } = useForm<FormValues>({
    resolver: zodResolver(formSchema),
    defaultValues: { amount: '', receiptNo: '', description: '' },
  });

  const options = saleDateChoices(today, selectedDay);
  const saleDay = pinnedDay ?? selectedDay;
  const canPickHousehold =
    hasPermission('Households.View') || hasPermission('Households.ViewBasic');

  const send = () =>
    guard(async () => {
      if (!online || !household) return;
      setError(null);
      const values = getValues();
      const parsed = parseMoneyInput(values.amount, SALE_LIMITS);
      if (!parsed.ok) {
        setStage('form');
        return;
      }
      const receiptNo = values.receiptNo.trim();
      const day = pinnedDay ?? selectedDay;
      const description = values.description.trim() === '' ? null : values.description.trim();
      // Parmak izi sunucunun "aynı veri" karşılaştırmasıyla aynıdır: hane + kuruş + (normalleştirilmiş) fiş no.
      // Tarih ve açıklama dahil değil: yalnızca onlar değişince AYNI kimlik gider, sunucu ikinci satış yazmaz.
      const fingerprint = [household.id, parsed.cents, normalizeReceiptNo(receiptNo)].join('|');
      // Sonucu belirsiz kalmış önceki gönderimin kimliği (ekrandan çıkıp dönülse de) varsa o kullanılır.
      const clientId = pendingIds.getOrCreate(userId, SCOPE, fingerprint);
      try {
        const result = await create.mutateAsync({
          data: {
            clientId,
            householdId: household.id,
            amount: parsed.value,
            receiptNo,
            description,
            saleDate: day,
          },
        });
        // Başarıda (alreadyExisted dahil) kimlik silinir: gerçek ikinci aynı tutarlı satış yeni kimlikle yazılabilsin.
        pendingIds.delete(userId, SCOPE, fingerprint);
        setDone(result.data);
        setStage('form');
        setPinnedDay(null);
        setHousehold(null);
        setSelectedDay(today);
        reset();
        await Promise.all([
          invalidateByPrefix(client, SHOP_PREFIX),
          invalidateByPrefix(client, LEDGER_PREFIX),
        ]);
      } catch (e) {
        if (isUncertain(e)) {
          setError(
            'Bağlantı koptu ya da yanıt alınamadı. Satış kaydedilmiş olabilir. Aynı bilgilerle "Kaydet"e tekrar basmak güvenlidir; ikinci kez yazılmaz.' +
              (canListCreditSales(hasPermission)
                ? ' Bilgileri değiştirecekseniz ya da baştan gireceksiniz önce "Bugünkü satışlarım"a bakın.'
                : ''),
          );
        } else {
          if (isClientIdConflict(e)) pendingIds.delete(userId, SCOPE, fingerprint);
          setError(describeShopError(e));
          // Fiş no çakışması: mevcut satış bugünkü listede olabilir; liste güncel dursun.
          void invalidateByPrefix(client, SHOP_PREFIX);
        }
      }
    });

  // Alan hataları ve hane eksiği aynı anda gösterilir (biri düzelince öbürü ortaya çıkmasın).
  const next = handleSubmit(
    () => {
      if (!household) {
        setHouseholdError('Önce haneyi seçin.');
        return;
      }
      setHouseholdError(undefined);
      setError(null);
      setPinnedDay(selectedDay);
      setStage('summary');
    },
    () => {
      if (!household) setHouseholdError('Önce haneyi seçin.');
    },
  );

  const values = getValues();
  const parsedNow = parseMoneyInput(values.amount, SALE_LIMITS);

  return (
    <Screen scrollToTopKey={tick}>
      <OfflineNotice online={online} />
      {error && <Notice kind="error">{error}</Notice>}
      {done && (
        <InfoCard
          title={
            done.alreadyExisted
              ? 'Bu satış zaten kayıtlıydı; yeni kayıt YAZILMADI'
              : 'Satış kaydedildi'
          }
          accessibilityLabel={`${done.alreadyExisted ? 'Bu satış zaten kayıtlıydı, yeni kayıt yazılmadı' : 'Satış kaydedildi'}. ${done.sale.householdName}, üye no ${done.sale.memberNo}, ${formatMoney(done.sale.amount)}, satış tarihi ${formatTurkeyDate(done.sale.saleDate)}`}
        >
          <Text variant="bodyLarge">{`${done.sale.householdName} (üye no ${done.sale.memberNo})`}</Text>
          <Text variant="titleMedium">{formatMoney(done.sale.amount)}</Text>
          <Text variant="bodyMedium">{`Kayıtlı satışın tarihi: ${formatTurkeyDate(done.sale.saleDate)}`}</Text>
          {done.alreadyExisted && (
            <Text variant="bodyLarge">
              {done.sale.isCancelled
                ? 'Kayıtlı satış iptal edilmiş; hanenin hesabında borç yok. Satış geçerliyse yeniden girin.'
                : 'Bu ayrı bir satışsa yeniden girin.'}
            </Text>
          )}
        </InfoCard>
      )}
      <Text variant="titleLarge" accessibilityRole="header">
        Veresiye satış
      </Text>
      {canListCreditSales(hasPermission) && (
        <BigButton mode="outlined" onPress={() => navigation.navigate('CreditSalesToday')}>
          Bugünkü satışlarım
        </BigButton>
      )}
      {stage === 'form' ? (
        <>
          {canPickHousehold ? (
            <HouseholdPicker
              value={household}
              onChange={(h) => {
                setHousehold(h);
                setHouseholdError(undefined);
                setDone(null);
              }}
              error={householdError}
            />
          ) : (
            <Notice kind="info">Hane aramak için yetkiniz yok.</Notice>
          )}
          <FormTextField
            control={control}
            name="amount"
            label="Fiş toplamı (₺)"
            keyboardType="decimal-pad"
            maxLength={12}
          />
          <FormTextField
            control={control}
            name="receiptNo"
            label="Fiş no (örnek: 1712-01)"
            maxLength={50}
          />
          <FormTextField
            control={control}
            name="description"
            label="Açıklama (isteğe bağlı)"
            maxLength={300}
          />
          <Text variant="titleMedium">Satış tarihi</Text>
          <View style={styles.dates}>
            {options.map((o) => (
              <BigButton
                key={o.date}
                mode={o.date === selectedDay ? 'contained' : 'outlined'}
                style={styles.date}
                // Paper düğmesi `accessibilityState`i kendisi yazar; seçili olduğu etikette söylenir.
                accessibilityLabel={`${o.label}, ${o.text}${o.date === selectedDay ? ', seçili' : ''}`}
                onPress={() => setSelectedDay(o.date)}
              >
                {`${o.label}\n${o.text}`}
              </BigButton>
            ))}
          </View>
          <Text variant="bodyMedium">
            Veresiye en çok 2 gün öncesine kadar girilir. Daha eski tarih için muhasebeye başvurun.
          </Text>
          <BigButton onPress={() => void next()}>Devam</BigButton>
        </>
      ) : (
        <InfoCard title="Satış özeti">
          <Row label="Hane" strong>
            {household ? `${household.name} (üye no ${household.memberNo})` : '-'}
          </Row>
          <Row label="Tutar" strong>
            {parsedNow.ok ? formatMoney(parsedNow.value) : '-'}
          </Row>
          <Row label="Fiş no">{values.receiptNo.trim() || '-'}</Row>
          {values.description.trim() !== '' && (
            <Row label="Açıklama">{values.description.trim()}</Row>
          )}
          <Row label="Tarih">{formatTurkeyDate(saleDay)}</Row>
          <Text variant="bodyLarge">
            Kaydedilince tutar hanenin hesabına borç yazılır. Bilgileri kontrol edin.
          </Text>
          <BigButton loading={create.isPending} disabled={!online} onPress={() => void send()}>
            Kaydet
          </BigButton>
          <BigButton mode="outlined" disabled={create.isPending} onPress={() => setStage('form')}>
            Düzelt
          </BigButton>
        </InfoCard>
      )}
    </Screen>
  );
}

const styles = StyleSheet.create({
  dates: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  date: { flexGrow: 1, flexBasis: 100 },
});
