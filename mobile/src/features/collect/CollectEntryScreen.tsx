import { zodResolver } from '@hookform/resolvers/zod';
import { useIsFocused } from '@react-navigation/native';
import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import { useEffect, useRef, useState } from 'react';
import { Controller, useForm } from 'react-hook-form';
import { Text, TextInput } from 'react-native-paper';
import { readMilkDevice } from '../../api/generated/endpoints/süt-takip/süt-takip';
import { ApiError } from '../../api/errors';
import { useAuth } from '../../auth/AuthContext';
import { BigButton } from '../../components/BigButton';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { InfoCard } from '../../components/InfoCard';
import { Notice } from '../../components/Notice';
import { Screen } from '../../components/Screen';
import { Tag } from '../../components/Tag';
import { useNotice } from '../../components/useNotice';
import { formatKg } from '../../lib/format';
import { addDays, daysBetween } from '../../lib/turkeyTime';
import type { AppStackParamList } from '../../navigation/types';
import { cellOf, isUnusualKg, nextEmptyHousehold } from '../../offline/collectModel';
import { entryFormSchema, type EntryFormValues } from '../../offline/collectSchemas';
import { defaultSession } from '../../offline/clock';
import { isAmbiguousDot, kgToInputText, normalizeDecimal, parseKgInput } from '../../offline/kg';
import { useOffline } from '../../offline/OfflineContext';
import type { PkgHousehold } from '../../offline/types';
import { OfflineBanner } from './OfflineBanner';
import { STATUS_TEXT, STATUS_TONE, longDateLabel, sessionLabel } from './labels';

type Props = NativeStackScreenProps<AppStackParamList, 'CollectEntry'>;

interface Reading {
  kg: string;
  readingId: string;
  measuredAt: string;
}

export default function CollectEntryScreen({ navigation, route }: Props) {
  const { householdId, date, session, routeId, saved } = route.params;
  const auth = useAuth();
  const o = useOffline();
  const { pkg, queue } = o;

  // Bu ekran açıkken (yazılan değer varken) internetsiz moddan normal moda geçilmez.
  const { holdOffline } = auth;
  // Yalnızca ekran odaktayken tutulur (geri dönülünce hemen bırakılır).
  const focused = useIsFocused();
  useEffect(() => (focused ? holdOffline() : undefined), [focused, holdOffline]);

  const household: PkgHousehold | null =
    pkg?.households.find((h) => h.id === householdId) ??
    (() => {
      const q = queue.find((r) => r.householdId === householdId);
      if (q) return { id: householdId, memberNo: q.memberNo, displayName: q.displayName };
      const rec = pkg?.records.find((r) => r.householdId === householdId);
      return rec ? { id: householdId, memberNo: rec.memberNo, displayName: rec.displayName } : null;
    })();
  const cell = cellOf(pkg, queue, householdId, date, session);
  const maxKg = pkg?.maxKg ?? '2000';

  const [editing, setEditing] = useState(false);
  const [reading, setReading] = useState<Reading | null>(null);
  const [readingBusy, setReadingBusy] = useState(false);
  const [saving, setSaving] = useState(false);
  const savingRef = useRef(false);
  /** Sıradaki onay sorusu: değer yüksek / "1.250" belirsiz / telefon saati şüpheli (bugün doğru mu). */
  const [ask, setAsk] = useState<{
    type: 'high' | 'dot' | 'clock';
    kgText: string;
    next: boolean;
    done: Set<string>;
  } | null>(null);
  const [clockRefused, setClockRefused] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [notice, setNotice, tick] = useNotice<{ kind: 'error' | 'info'; text: string }>();

  const { control, handleSubmit, setValue } = useForm<EntryFormValues>({
    resolver: zodResolver(entryFormSchema(maxKg)),
    defaultValues: { kg: '' },
  });

  const startEdit = () => {
    if (!cell.queue) return;
    setValue('kg', kgToInputText(cell.queue.kg));
    setReading(
      cell.queue.source === 'Device' && cell.queue.deviceReadingId
        ? {
            kg: cell.queue.kg,
            readingId: cell.queue.deviceReadingId,
            measuredAt: cell.queue.measuredAt,
          }
        : null,
    );
    setEditing(true);
  };

  const finish = (message: string, next: boolean) => {
    if (next && pkg) {
      const nextHousehold = nextEmptyHousehold({
        pkg,
        queue,
        routeId: routeId ?? null,
        date,
        session,
        currentId: householdId,
      });
      if (nextHousehold) {
        navigation.replace('CollectEntry', {
          householdId: nextHousehold.id,
          date,
          session,
          routeId,
          saved: message,
        });
        return;
      }
      navigation.navigate('Collect', {
        saved: `${message} Güzergahtaki tüm haneler girildi.`,
      });
      return;
    }
    navigation.navigate('Collect', { saved: message });
  };

  const run = async (kgText: string, next: boolean, done: Set<string> = new Set()) => {
    if (savingRef.current || !household) return;
    const parsed = parseKgInput(kgText);
    if (!parsed.ok) return;
    setClockRefused(false);
    const stop = (type: 'high' | 'dot' | 'clock') => {
      setAsk({ type, kgText, next, done });
    };
    // "1.250": 1,25 kg mı, 1250 kg mı? Kullanıcıya sorulur (sessizce bir yoruma karar verilmez).
    if (!done.has('dot') && isAmbiguousDot(kgText)) return stop('dot');
    if (!done.has('high') && isUnusualKg(parsed.grams, householdId, pkg)) return stop('high');
    // Telefon saati şüpheliyse (yanlış gün riski) yeni kayıttan önce bugünün tarihi sorulur; gün başına bir kez.
    if (!editing && !done.has('clock') && o.checkClock() && !o.isDateConfirmed(o.today)) {
      return stop('clock');
    }
    savingRef.current = true;
    setSaving(true);
    setNotice(null);
    try {
      const fromDevice = reading !== null && reading.kg === parsed.value;
      const source = fromDevice ? ('Device' as const) : ('Manual' as const);
      const deviceReadingId = fromDevice ? reading.readingId : null;
      const measuredAt = fromDevice ? reading.measuredAt : null;
      const label = `${household.memberNo} ${household.displayName}: ${formatKg(parsed.value)}`;
      if (editing && cell.queue) {
        const r = await o.editEntry(cell.queue.clientId, {
          kg: parsed.value,
          source,
          deviceReadingId,
          measuredAt,
        });
        if (r === 'ok') return finish(`Değiştirildi. ${label}. Telefonda saklandı.`, next);
        if (r === 'locked') {
          setEditing(false);
          setNotice({
            kind: 'error',
            text: 'Bu kayıt gönderilmeye başlandı; artık değiştirilemez. Sonuç gelince gerekirse düzeltme yapılır.',
          });
          return;
        }
        setNotice({
          kind: 'error',
          text: 'Değişiklik telefona yazılamadı. Yazdığınız değer ekranda duruyor; tekrar deneyin.',
        });
        return;
      }
      const res = await o.saveEntry({
        household,
        date,
        session,
        kg: parsed.value,
        source,
        deviceReadingId,
        measuredAt,
      });
      switch (res.kind) {
        case 'saved':
          return finish(`Kaydedildi. ${label}. Telefonda saklandı, gönderilecek.`, next);
        case 'duplicate':
        case 'filled':
          setNotice({
            kind: 'error',
            text: 'Bu hane için bu sağıma zaten kayıt var. Yeni kayıt girilmedi.',
          });
          return;
        case 'notAllowed':
          setNotice({
            kind: 'error',
            text: 'Bu günün kaydı artık girilemiyor, süre geçti. Muhasebeye söyleyin.',
          });
          return;
        case 'noPackage':
          setNotice({
            kind: 'error',
            text: 'Hane listesi telefonda yok. İnternete bağlanıp listeyi indirin.',
          });
          return;
        case 'dbError':
          setNotice({
            kind: 'error',
            text: 'KAYIT TELEFONA YAZILAMADI. Yazdığınız değer ekranda duruyor, silinmedi. Tekrar deneyin; olmazsa telefonda boş yer olup olmadığına bakın ve muhasebeye haber verin.',
          });
          return;
      }
    } finally {
      savingRef.current = false;
      setSaving(false);
    }
  };

  const answer = (step: string) => {
    const pending = ask;
    setAsk(null);
    if (pending) void run(pending.kgText, pending.next, new Set([...pending.done, step]));
  };

  /** Telefon tarihi yanlış: gerçek gün seçilir. Kayıt yapılmaz; tarih ekranda değişir, kullanıcı görüp yeniden kaydeder. */
  const pickToday = (day: string) => {
    const newDate = addDays(date, daysBetween(o.today, day));
    o.setTodayManually(day);
    navigation.setParams({ date: newDate });
    setClockRefused(false);
    setNotice({
      kind: 'info',
      text: `Kayıt tarihi ${longDateLabel(newDate)} oldu. Doğruysa yeniden Kaydet'e basın.`,
    });
  };

  const submit = (next: boolean) => void handleSubmit((values) => run(values.kg, next))();

  const readDevice = async () => {
    if (!o.online || auth.status === 'offline') {
      setNotice({ kind: 'info', text: 'İnternet yok. Değeri elle yazın.' });
      return;
    }
    setReadingBusy(true);
    setNotice(null);
    try {
      const res = await readMilkDevice({ householdId, session });
      const kg = normalizeDecimal(res.data.kg);
      setValue('kg', kgToInputText(kg), { shouldValidate: true });
      setReading({ kg, readingId: res.data.readingId, measuredAt: res.data.measuredAt });
    } catch (e) {
      const unavailable =
        e instanceof ApiError && (e.status === 503 || e.code === 'device_unavailable');
      const network = e instanceof ApiError && e.isNetworkError;
      setNotice({
        kind: 'info',
        text: unavailable
          ? 'Cihaz şu an okunamıyor. Değeri elle yazın.'
          : network
            ? 'Bağlantı yok. Değeri elle yazın.'
            : 'Cihazdan okunamadı. Değeri elle yazın.',
      });
    } finally {
      setReadingBusy(false);
    }
  };

  const removeEntry = async () => {
    if (!cell.queue) return;
    const r = await o.deleteEntry(cell.queue.clientId);
    if (r === 'ok') return navigation.navigate('Collect', { saved: 'Kayıt silindi.' });
    setNotice({
      kind: 'error',
      text:
        r === 'locked'
          ? 'Bu kayıt gönderilmeye başlandı; artık silinemez.'
          : 'Kayıt silinemedi. Tekrar deneyin.',
    });
  };

  const header = (
    <>
      <Text variant="headlineSmall" accessibilityRole="header">
        {household?.displayName ?? 'Hane'}
      </Text>
      <Text variant="titleLarge">{`Üye no: ${household?.memberNo ?? '-'}`}</Text>
      <Text variant="titleLarge" accessibilityLabel={`Tarih: ${longDateLabel(date)}`}>
        {longDateLabel(date)}
      </Text>
      <Text variant="titleMedium">{`${sessionLabel(session)} sağımı`}</Text>
    </>
  );

  // Seçili gün bugünse ve saat sağımla uyuşmuyorsa uyarılır (yanlışlıkla akşama sabah yazmayı önler).
  const nowSession = defaultSession(o.now());
  const sessionMismatch = date === o.today && session !== nowSession;

  const showForm = household && (cell.status === 'empty' || editing);

  return (
    <Screen scrollToTopKey={tick}>
      <OfflineBanner />
      {saved && <Notice kind="info">{saved}</Notice>}
      {notice && <Notice kind={notice.kind}>{notice.text}</Notice>}
      {header}
      {sessionMismatch && (
        <Notice kind="info">{`Şu an ${sessionLabel(nowSession).toLowerCase()}. ${sessionLabel(session)} sağımına yazıyorsunuz.`}</Notice>
      )}
      {clockRefused && (
        <>
          <Notice kind="error">
            Kayıt yapılmadı. Telefonun saati yanlış: Ayarlardan otomatik tarih ve saati açın,
            internete bağlanıp listeyi yenileyin. Yazdığınız değer ekranda duruyor.
          </Notice>
          <Text variant="titleLarge">İnternet yoksa: bugün hangi gün?</Text>
          {[-2, -1, 1, 2].map((n) => {
            const day = addDays(o.today, n);
            return (
              <BigButton key={day} mode="outlined" onPress={() => pickToday(day)}>
                {longDateLabel(day)}
              </BigButton>
            );
          })}
        </>
      )}

      {!household && <Notice kind="error">Hane bulunamadı. Listeye dönüp tekrar seçin.</Notice>}

      {household && !showForm && (
        <CellInfo
          cell={cell}
          canCorrectOnline={o.online && auth.status === 'authenticated'}
          onEdit={startEdit}
          onDelete={() => setConfirmDelete(true)}
          onCorrect={() =>
            cell.record && navigation.navigate('CollectCorrect', { recordId: cell.record.id })
          }
          onQueue={() => navigation.navigate('CollectQueue')}
        />
      )}

      {showForm && (
        <>
          <Controller
            control={control}
            name="kg"
            render={({ field, fieldState }) => (
              <>
                <TextInput
                  mode="outlined"
                  label="Süt miktarı (kg)"
                  accessibilityLabel="Süt miktarı (kg)"
                  testID="kg-input"
                  value={field.value}
                  onChangeText={(t) => {
                    field.onChange(t);
                    setNotice(null);
                  }}
                  onBlur={field.onBlur}
                  keyboardType="decimal-pad"
                  inputMode="decimal"
                  autoComplete="off"
                  importantForAutofill="no"
                  autoCorrect={false}
                  error={!!fieldState.error}
                  style={{ fontSize: 32 }}
                  contentStyle={{ paddingVertical: 12 }}
                  right={<TextInput.Affix text="kg" textStyle={{ fontSize: 22 }} />}
                />
                {fieldState.error && (
                  <Notice kind="error">{fieldState.error.message ?? 'Miktar geçersiz.'}</Notice>
                )}
              </>
            )}
          />
          <BigButton
            mode="outlined"
            loading={readingBusy}
            disabled={!o.online || auth.status === 'offline'}
            onPress={() => void readDevice()}
          >
            Cihazdan oku
          </BigButton>
          {(!o.online || auth.status === 'offline') && (
            <Text variant="bodyMedium">İnternet yok: değeri elle yazın.</Text>
          )}
          <BigButton loading={saving} onPress={() => submit(false)}>
            {editing ? 'Değişikliği kaydet' : 'Kaydet'}
          </BigButton>
          {!editing && pkg && pkg.routes.length > 0 && (
            <BigButton loading={saving} onPress={() => submit(true)}>
              Kaydet, sıradaki hane
            </BigButton>
          )}
        </>
      )}

      <ConfirmDialog
        visible={ask?.type === 'high'}
        title="Değer çok yüksek görünüyor"
        message={`Yazdığınız miktar bu hane için alışılmadık derecede yüksek: ${ask ? formatKg(parseKgValue(ask.kgText)) : ''}. Doğru mu?`}
        confirmLabel="Evet, doğru"
        cancelLabel="Hayır, düzelteyim"
        onCancel={() => setAsk(null)}
        onConfirm={() => answer('high')}
      />
      <ConfirmDialog
        visible={ask?.type === 'dot'}
        title="Miktar anlaşılamadı"
        message={`${ask ? formatKg(parseKgValue(ask.kgText)) : ''} mı demek istediniz?`}
        confirmLabel="Evet"
        cancelLabel="Hayır, düzelteyim"
        onCancel={() => setAsk(null)}
        onConfirm={() => answer('dot')}
      />
      <ConfirmDialog
        visible={ask?.type === 'clock'}
        title="Tarih doğru mu?"
        message={`Bugün ${longDateLabel(o.today)} mi?`}
        confirmLabel="Evet"
        cancelLabel="Hayır"
        onCancel={() => {
          setAsk(null);
          setClockRefused(true);
        }}
        onConfirm={() => {
          o.confirmDate(o.today);
          answer('clock');
        }}
      />
      <ConfirmDialog
        visible={confirmDelete}
        title="Kayıt silinsin mi?"
        message="Bu kayıt henüz gönderilmedi. Silerseniz telefondan kalkar."
        confirmLabel="Evet, sil"
        onCancel={() => setConfirmDelete(false)}
        onConfirm={() => {
          setConfirmDelete(false);
          void removeEntry();
        }}
      />
    </Screen>
  );
}

const parseKgValue = (text: string) => {
  const p = parseKgInput(text);
  return p.ok ? p.value : '0';
};

function CellInfo({
  cell,
  canCorrectOnline,
  onEdit,
  onDelete,
  onCorrect,
  onQueue,
}: {
  cell: ReturnType<typeof cellOf>;
  canCorrectOnline: boolean;
  onEdit: () => void;
  onDelete: () => void;
  onCorrect: () => void;
  onQueue: () => void;
}) {
  const q = cell.queue;
  return (
    <>
      <InfoCard title="Bu sağım için kayıt var">
        <Tag tone={STATUS_TONE[cell.status]}>{STATUS_TEXT[cell.status]}</Tag>
        {cell.kg && <Text variant="headlineSmall">{formatKg(cell.kg)}</Text>}
      </InfoCard>
      {cell.status === 'queued' && q && !q.sendStarted && (
        <>
          <BigButton onPress={onEdit}>Değeri değiştir</BigButton>
          <BigButton mode="outlined" onPress={onDelete}>
            Kaydı sil
          </BigButton>
        </>
      )}
      {cell.status === 'queued' && q?.sendStarted && (
        <Notice kind="info">
          Bu kayıt gönderilmeye başlandı, sonucu henüz bilinmiyor. Sunucuya yazılmış olabileceği
          için değiştirilemez. Sonuç gelince gerekirse düzeltme yapabilirsiniz.
        </Notice>
      )}
      {cell.status === 'queued' && q?.lastErrorMessage && (
        <Text variant="bodyMedium">{q.lastErrorMessage}</Text>
      )}
      {cell.status === 'sent' && cell.record?.canCorrect && canCorrectOnline && (
        <BigButton onPress={onCorrect}>Düzelt</BigButton>
      )}
      {cell.status === 'sent' && cell.record?.canCorrect && !canCorrectOnline && (
        <Notice kind="info">Düzeltme için internet gerekir.</Notice>
      )}
      {cell.status === 'sent' && cell.record && !cell.record.canCorrect && (
        <Notice kind="info">
          Bu kaydı siz düzeltemezsiniz. Düzeltme için muhasebeye başvurun.
        </Notice>
      )}
      {cell.status === 'other' && (
        <Notice kind="info">
          Bu sağımı başka bir toplayıcı girdi. Değişiklik için muhasebeye başvurun.
        </Notice>
      )}
      {cell.status === 'problem' && (
        <>
          <Notice kind="error">
            Bu kayıt sorunlu. Ayrıntı için Gönderilecekler ekranına bakın.
          </Notice>
          <BigButton onPress={onQueue}>Gönderilecekler</BigButton>
        </>
      )}
    </>
  );
}
