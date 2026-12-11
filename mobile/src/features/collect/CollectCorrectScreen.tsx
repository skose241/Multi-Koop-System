import { zodResolver } from '@hookform/resolvers/zod';
import { useIsFocused } from '@react-navigation/native';
import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useEffect, useRef, useState } from 'react';
import { Controller, useForm } from 'react-hook-form';
import { View } from 'react-native';
import { Text, TextInput } from 'react-native-paper';
import { ApiError } from '../../api/errors';
import { correctMilkRecord } from '../../api/generated/endpoints/süt-takip/süt-takip';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { Notice } from '../../components/Notice';
import { Screen } from '../../components/Screen';
import { useNotice } from '../../components/useNotice';
import { formatKg } from '../../lib/format';
import { formatTurkeyDate } from '../../lib/turkeyTime';
import type { AppStackParamList } from '../../navigation/types';
import {
  REASON_CHOICES,
  correctFormSchema,
  type CorrectFormValues,
} from '../../offline/collectSchemas';
import { kgToInputText, parseKgInput, toGrams } from '../../offline/kg';
import { useOffline } from '../../offline/OfflineContext';
import { getOfflineStore } from '../../offline/store';
import { OfflineBanner } from './OfflineBanner';
import { sessionLabel } from './labels';

type Props = NativeStackScreenProps<AppStackParamList, 'CollectCorrect'>;

/**
 * Gönderilmiş kaydı düzeltme (yalnızca çevrimiçi). Yanıt kaybolursa KÖRLEMESİNE tekrarlanmaz: önce paket yenilenip
 * sonuç okunur; okunamazsa "Durumu kontrol et" yapılana kadar yeni düzeltme gönderilmez.
 */
export default function CollectCorrectScreen({ navigation, route }: Props) {
  const { recordId, suggestedKg, queueId } = route.params;
  const auth = useAuth();
  const o = useOffline();
  const record = o.pkg?.records.find((r) => r.id === recordId) ?? null;
  const maxKg = o.pkg?.maxKg ?? '2000';
  const { holdOffline } = auth;
  // Yalnızca ekran odaktayken tutulur (geri dönülünce hemen bırakılır).
  const focused = useIsFocused();
  useEffect(() => (focused ? holdOffline() : undefined), [focused, holdOffline]);

  const [notice, setNotice, tick] = useNotice<{ kind: 'error' | 'info'; text: string }>();
  const [saving, setSaving] = useState(false);
  const savingRef = useRef(false);
  /** Yanıt alınamadı ve sonuç da okunamadı: durum doğrulanana kadar yeni düzeltme yok. */
  const [unknown, setUnknown] = useState<number | null>(null);

  const { control, handleSubmit, setValue } = useForm<CorrectFormValues>({
    resolver: zodResolver(correctFormSchema(maxKg)),
    defaultValues: { kg: suggestedKg ? kgToInputText(suggestedKg) : '', reason: '' },
  });

  const done = async (message: string) => {
    if (queueId) await o.dismissProblem(queueId);
    navigation.navigate('Collect', { saved: message });
  };

  const verify = async (attemptedGrams: number): Promise<'applied' | 'notApplied' | 'unknown'> => {
    const r = await o.refreshPackage(true);
    if (r !== 'ok') return 'unknown';
    // `o.pkg` yenilenene kadar beklemek yerine doğrudan depodan okunur.
    try {
      return await readBack(attemptedGrams);
    } catch {
      return 'unknown';
    }
  };

  const readBack = async (attemptedGrams: number): Promise<'applied' | 'notApplied'> => {
    const repo = await getOfflineStore();
    const uid = o.userId;
    const pkg = uid ? await repo.getPackage(uid) : null;
    const rec = pkg?.records.find((r) => r.id === recordId);
    return rec && toGrams(rec.kg) === attemptedGrams ? 'applied' : 'notApplied';
  };

  const run = async (values: CorrectFormValues) => {
    if (savingRef.current || !record) return;
    const parsed = parseKgInput(values.kg);
    if (!parsed.ok) return;
    if (parsed.grams === toGrams(record.kg)) {
      setNotice({
        kind: 'error',
        text: 'Yeni değer mevcut değerle aynı. Farklı bir miktar yazın.',
      });
      return;
    }
    savingRef.current = true;
    setSaving(true);
    setNotice(null);
    try {
      await correctMilkRecord(recordId, {
        newKg: Number(parsed.value),
        reason: values.reason.trim(),
      });
      void o.refreshPackage(true);
      await done(`Düzeltildi: ${formatKg(parsed.value)}.`);
    } catch (e) {
      const status = e instanceof ApiError ? e.status : 0;
      if (
        e instanceof ApiError &&
        status >= 400 &&
        status < 500 &&
        status !== 408 &&
        status !== 429
      ) {
        // Sunucu açıkça reddetti: düzeltme yapılmadı.
        setNotice({
          kind: 'error',
          text: e.detail ?? e.title ?? 'Düzeltme kabul edilmedi. Muhasebeye başvurun.',
        });
      } else {
        // Yanıt kayboldu ya da sunucu hatası: düzeltme yapılmış OLABİLİR. Önce sonucu oku.
        const v = await verify(parsed.grams);
        if (v === 'applied') {
          await done(`Düzeltildi: ${formatKg(parsed.value)}.`);
        } else if (v === 'notApplied') {
          setNotice({
            kind: 'info',
            text: 'Düzeltme yapılmamış görünüyor. İsterseniz tekrar deneyin.',
          });
        } else {
          setUnknown(parsed.grams);
          setNotice({
            kind: 'error',
            text: 'Düzeltmenin yapılıp yapılmadığı bilinmiyor. Aynı düzeltmeyi tekrar göndermeyin; önce "Durumu kontrol et" düğmesine basın.',
          });
        }
      }
    } finally {
      savingRef.current = false;
      setSaving(false);
    }
  };

  const check = async () => {
    if (unknown === null) return;
    setSaving(true);
    try {
      const v = await verify(unknown);
      if (v === 'applied') return await done('Düzeltme yapılmış. Kayıt güncel.');
      if (v === 'notApplied') {
        setUnknown(null);
        setNotice({ kind: 'info', text: 'Düzeltme yapılmamış. İsterseniz tekrar deneyin.' });
      } else {
        setNotice({ kind: 'error', text: 'Hâlâ bağlanılamadı. Biraz sonra tekrar kontrol edin.' });
      }
    } finally {
      setSaving(false);
    }
  };

  const offline = auth.status !== 'authenticated' || !o.online;

  return (
    <Screen scrollToTopKey={tick}>
      <OfflineBanner />
      {notice && <Notice kind={notice.kind}>{notice.text}</Notice>}
      {!record ? (
        <Notice kind="error">
          Kayıt bulunamadı. Süt toplama ekranına dönüp listeyi yenileyin.
        </Notice>
      ) : (
        <>
          <Text variant="headlineSmall" accessibilityRole="header">
            {record.displayName}
          </Text>
          <Text variant="titleLarge">{`Üye no: ${record.memberNo}`}</Text>
          <Text variant="titleMedium">{`${formatTurkeyDate(record.collectionDate)} · ${sessionLabel(record.session)} sağımı`}</Text>
          <Text variant="titleMedium">{`Şimdiki değer: ${formatKg(record.kg)}`}</Text>
          {offline && <Notice kind="info">Düzeltme için internet gerekir.</Notice>}
          <Controller
            control={control}
            name="kg"
            render={({ field, fieldState }) => (
              <>
                <TextInput
                  mode="outlined"
                  label="Doğru miktar (kg)"
                  accessibilityLabel="Doğru miktar (kg)"
                  testID="correct-kg-input"
                  value={field.value}
                  onChangeText={field.onChange}
                  onBlur={field.onBlur}
                  keyboardType="decimal-pad"
                  inputMode="decimal"
                  error={!!fieldState.error}
                  style={{ fontSize: 32 }}
                  right={<TextInput.Affix text="kg" textStyle={{ fontSize: 22 }} />}
                />
                {fieldState.error && <Notice kind="error">{fieldState.error.message ?? ''}</Notice>}
              </>
            )}
          />
          <Text variant="titleMedium">Neden düzeltiyorsunuz?</Text>
          <View style={{ flexDirection: 'row', gap: 12 }}>
            {REASON_CHOICES.map((c) => (
              <BigButton
                key={c}
                style={{ flex: 1 }}
                mode="outlined"
                onPress={() => setValue('reason', c, { shouldValidate: true })}
              >
                {c}
              </BigButton>
            ))}
          </View>
          <Controller
            control={control}
            name="reason"
            render={({ field, fieldState }) => (
              <>
                <TextInput
                  mode="outlined"
                  label="Gerekçe"
                  accessibilityLabel="Gerekçe"
                  testID="reason-input"
                  value={field.value}
                  onChangeText={field.onChange}
                  onBlur={field.onBlur}
                  error={!!fieldState.error}
                  maxLength={300}
                  style={{ fontSize: 20 }}
                />
                {fieldState.error && <Notice kind="error">{fieldState.error.message ?? ''}</Notice>}
              </>
            )}
          />
          {unknown !== null ? (
            <BigButton loading={saving} disabled={offline} onPress={() => void check()}>
              Durumu kontrol et
            </BigButton>
          ) : (
            <BigButton loading={saving} disabled={offline} onPress={() => void handleSubmit(run)()}>
              Düzeltmeyi kaydet
            </BigButton>
          )}
        </>
      )}
    </Screen>
  );
}
