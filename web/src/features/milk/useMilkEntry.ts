import { useQueryClient } from '@tanstack/react-query';
import { App } from 'antd';
import { useRef, useState } from 'react';
import { ApiError } from '../../api/errors';
import { readMilkDevice, useRecordMilk } from '../../api/generated/endpoints/süt-takip/süt-takip';
import type {
  MilkDeviceReadingDto,
  MilkSession,
  RecordMilkRequest,
} from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { formatQuantity } from '../../lib/format';
import { parseKg } from '../../lib/kgInput';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { newClientId } from './ids';

interface EntryState {
  /** Hedef hücre (hane + gün + sağım). Hedef değişince UUID, miktar ve cihaz okuması sıfırlanır. */
  key: string;
  clientId: string;
  kgText: string;
  device: MilkDeviceReadingDto | null;
}

export interface MilkEntryResult {
  recordId: string;
  alreadyExisted: boolean;
  kg: number | string;
}

export interface ExistingRecordHint {
  id: string;
  kg: number | string;
  collectionDate: string;
  session: string;
}

/** Bu miktar ve üzeri girişte kullanıcıdan onay istenir (sunucu sınırı ayrıca geçerlidir). */
const LARGE_KG = 1000;

function fresh(key: string): EntryState {
  return { key, clientId: newClientId(), kgText: '', device: null };
}

/**
 * Tek bir hane/gün/sağım için süt kaydı girişi. İstemci UUID'si hedef açılınca üretilir, hata sonrası aynı kalır
 * (yeniden denemeler idempotent), başarıda yenilenir. Çift gönderim `isPending` ile engellenir.
 */
export function useMilkEntry(target: {
  householdId: string | null;
  date: string;
  session: MilkSession;
}) {
  const client = useQueryClient();
  const key = `${target.householdId ?? ''}|${target.date}|${target.session}`;
  const [state, setState] = useState<EntryState>(() => fresh(key));
  if (state.key !== key) setState(fresh(key));

  const [error, setError] = useState<{
    message: string;
    existing: ExistingRecordHint | null;
  } | null>(null);
  const [kgError, setKgError] = useState<string | null>(null);
  const [reading, setReading] = useState(false);
  const mutation = useRecordMilk();
  const { modal } = App.useApp();
  // Senkron kilit: state güncellemesi beklemeden aynı olaydaki ikinci tetiklemeyi (ör. çift Enter) engeller.
  const inFlight = useRef(false);

  const setKgText = (kgText: string) => {
    setKgError(null);
    setState((s) => ({ ...s, kgText }));
  };

  const readDevice = async () => {
    if (!target.householdId || reading) return;
    setReading(true);
    setError(null);
    try {
      const res = await readMilkDevice({
        householdId: target.householdId,
        session: target.session,
      });
      setState((s) => ({ ...s, device: res.data, kgText: formatQuantity(res.data.kg) }));
      setKgError(null);
    } catch (e) {
      setError({
        message:
          e instanceof ApiError && e.code === 'device_unavailable'
            ? 'Ölçüm cihazı yok ya da ulaşılamıyor. Değeri elle girin.'
            : describeError(e),
        existing: null,
      });
    } finally {
      setReading(false);
    }
  };

  const confirmLarge = (kg: string) =>
    new Promise<boolean>((resolve) =>
      modal.confirm({
        title: 'Emin misiniz?',
        content: `${formatQuantity(kg)} kg girmek üzeresiniz. Miktar doğruysa devam edin.`,
        okText: 'Evet, kaydet',
        cancelText: 'Vazgeç',
        onOk: () => resolve(true),
        onCancel: () => resolve(false),
      }),
    );

  /** Başarılıysa sonucu döner; hata durumunda null (hata `error` alanına yazılır, UUID korunur). */
  const submit = async (): Promise<MilkEntryResult | null> => {
    if (inFlight.current || mutation.isPending || !target.householdId) return null;
    inFlight.current = true;
    try {
      return await doSubmit();
    } finally {
      inFlight.current = false;
    }
  };

  const doSubmit = async (): Promise<MilkEntryResult | null> => {
    const householdId = target.householdId;
    if (!householdId) return null;
    const parsed = parseKg(state.kgText);
    if (!parsed.ok) {
      setKgError(parsed.error);
      return null;
    }
    if (Number(parsed.value) >= LARGE_KG && !(await confirmLarge(parsed.value))) return null;
    setError(null);
    // Okunan değer cihazdan geldiyse ve kullanıcı değiştirmediyse kaynak "cihaz"; değiştirdiyse elle giriştir.
    const fromDevice = state.device !== null && Number(parsed.value) === Number(state.device.kg);
    const request: RecordMilkRequest = {
      clientId: state.clientId,
      householdId,
      collectionDate: target.date,
      session: target.session,
      kg: parsed.value,
      measuredAt: fromDevice ? state.device!.measuredAt : null,
      source: fromDevice ? 'Device' : 'Manual',
      deviceReadingId: fromDevice ? state.device!.readingId : null,
    };
    try {
      const res = await mutation.mutateAsync({ data: request });
      await invalidateByPrefix(client, '/api/milk');
      await invalidateByPrefix(client, '/api/ledger');
      setState(fresh(key));
      return {
        recordId: res.data.record.id,
        alreadyExisted: res.data.alreadyExisted,
        kg: res.data.record.kg,
      };
    } catch (e) {
      const existing = e instanceof ApiError ? e.existingRecord : undefined;
      const idConflict = e instanceof ApiError && e.code === 'client_id_conflict';
      // Aynı UUID başka değerle gönderilmiş: bu UUID bir daha kullanılmaz.
      if (idConflict) setState((st) => ({ ...st, clientId: newClientId() }));
      setError({
        message: idConflict
          ? 'Bu kayıt farklı bir değerle zaten gönderilmiş; mevcut kaydı kontrol edin.'
          : describeError(e),
        existing:
          existing?.id !== undefined
            ? {
                id: existing.id,
                kg: existing.kg ?? 0,
                collectionDate: existing.collectionDate ?? target.date,
                session: existing.session ?? target.session,
              }
            : null,
      });
      return null;
    }
  };

  return {
    clientId: state.clientId,
    kgText: state.kgText,
    setKgText,
    kgError,
    device: state.device,
    readDevice,
    reading,
    submit,
    submitting: mutation.isPending,
    error,
    clearError: () => setError(null),
  };
}
