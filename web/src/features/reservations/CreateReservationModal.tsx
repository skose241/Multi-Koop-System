import { Alert, App, Button, Form, Input, Modal, Select, Space } from 'antd';
import { useState } from 'react';
import {
  useCreateReservation,
  useListReservationResources,
} from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import type { ReservationResourceDto, ResourceKind } from '../../api/generated/model';
import { formatQuantity, formatUnitPrice, toNumber } from '../../lib/format';
import { HouseholdSearchSelect, type HouseholdChoice } from '../milk/HouseholdSearchSelect';
import type { useRequestSubmit } from '../vet/useRequestSubmit';
import { useRefreshReservations, useReservationAccess } from './access';
import {
  KIND_LABEL,
  OverrideNotice,
  PoolWarning,
  describeReservationError,
  isOverridable,
  reasonError,
  violatedLimitNames,
} from './labels';
import { TimePickerFields } from './TimePickerFields';
import { endIso, gapToField, wallToIso } from './time';
import { useTurkeyToday } from './useTurkeyToday';
import { ApiError } from '../../api/errors';

export interface NewReservationInitial {
  resourceId?: string;
  date?: string;
  time?: string;
}

/**
 * Çalışanın çiftçi (hane) adına talep açması. İstemci UUID'si (`submit`) sayfada tutulur: istek sonucu belirsizse
 * aynı kimlikle yeniden gönderilir. Sunucu sınır ihlali bildirir ve `canOverride` ise hangi sınır olduğu yazılır,
 * gerekçe istenir ve AYNI talep gerekçeyle yeniden gönderilir. Çakışma aşılamaz.
 */
export function CreateReservationModal({
  open,
  initial,
  submit,
  onClose,
}: {
  open: boolean;
  initial?: NewReservationInitial;
  submit: ReturnType<typeof useRequestSubmit>;
  onClose: () => void;
}) {
  return (
    <Modal
      open={open}
      title="Çiftçi adına rezervasyon talebi"
      footer={null}
      width={620}
      onCancel={onClose}
      destroyOnHidden
    >
      <CreateForm initial={initial} submit={submit} onClose={onClose} />
    </Modal>
  );
}

function CreateForm({
  initial,
  submit,
  onClose,
}: {
  initial?: NewReservationInitial;
  submit: ReturnType<typeof useRequestSubmit>;
  onClose: () => void;
}) {
  const access = useReservationAccess();
  const today = useTurkeyToday();
  const { message } = App.useApp();
  const refresh = useRefreshReservations();
  const create = useCreateReservation();
  const resources = useListReservationResources();
  const [household, setHousehold] = useState<HouseholdChoice | null>(null);
  const [resourceId, setResourceId] = useState<string | undefined>(initial?.resourceId);
  const [date, setDate] = useState(initial?.date ?? today);
  const [time, setTime] = useState(initial?.time ?? '');
  const [minutes, setMinutes] = useState(60);
  const [note, setNote] = useState('');
  const [reasonFor, setReasonFor] = useState<string | null>(null);
  const [overrideError, setOverrideError] = useState<ApiError | null>(null);
  const [reason, setReason] = useState('');
  const [errors, setErrors] = useState<{ household?: string; resource?: string; time?: string }>(
    {},
  );
  const [serverError, setServerError] = useState<unknown>(null);

  const usable: ReservationResourceDto[] = (resources.data?.data ?? []).filter(
    (r) => r.isActive && access.canRequest(r.kind),
  );
  const selected = usable.find((r) => r.id === resourceId);
  const kinds = [...new Set(usable.map((r) => r.kind))] as ResourceKind[];

  const onFinish = async () => {
    setServerError(null);
    const next = {
      household: household ? undefined : 'Hane seçin.',
      resource: resourceId ? undefined : 'Kuyu ya da makine seçin.',
      time: time ? undefined : 'Başlangıç saatini seçin.',
    };
    setErrors(next);
    if (next.household || next.resource || next.time) return;
    if (overrideError && reasonError(reason)) {
      return; // eksik gerekçe uyarısı alanın altında yazıyor
    }
    try {
      const result = await submit.run((clientId) =>
        create.mutateAsync({
          data: {
            clientId,
            resourceId: resourceId!,
            startAt: wallToIso(date, time),
            endAt: endIso(date, time, minutes),
            householdId: household!.id,
            overrideReason: overrideError ? reason.trim() : null,
            note: note.trim() === '' ? null : note.trim(),
          },
        }),
      );
      if (!result) return;
      submit.renew();
      void message.success(
        result.data.alreadyExisted
          ? 'Bu talep daha önce zaten açılmıştı.'
          : 'Talep açıldı; onay bekliyor.',
      );
      await refresh();
      onClose();
    } catch (e) {
      if (isOverridable(e)) {
        // Önceki gerekçe başka bir sınır için yazılmışsa yeni ihlale taşınmaz.
        const limits = violatedLimitNames(e).join('|');
        if (reasonFor !== null && reasonFor !== limits) setReason('');
        setReasonFor(limits);
        setOverrideError(e);
        setServerError(null);
      } else {
        setServerError(e);
      }
    }
  };

  // Saat/kaynak değişirse sunucunun önceki sınır bildirimi bayatlar; gerekçe metni korunur.
  const edited = () => setOverrideError(null);

  const mustWriteReason = overrideError !== null ? reasonError(reason) : undefined;

  return (
    <Form layout="vertical" requiredMark={false} onFinish={() => void onFinish()}>
      <Alert
        type="info"
        showIcon
        style={{ marginBottom: 16 }}
        title="Talep çiftçi adına açılır; işlemi yapan siz, adına yapılan hane olarak kaydedilir."
      />
      <Form.Item
        label="Hane"
        validateStatus={errors.household ? 'error' : undefined}
        help={errors.household ?? 'Yalnızca aktif haneler seçilebilir.'}
      >
        <HouseholdSearchSelect value={household} onChange={setHousehold} />
      </Form.Item>
      <Form.Item
        label="Kuyu / makine"
        validateStatus={errors.resource ? 'error' : undefined}
        help={errors.resource}
      >
        <Select
          aria-label="Kuyu / makine"
          style={{ width: '100%' }}
          loading={resources.isPending}
          placeholder="Seçin"
          value={resourceId}
          options={kinds.map((k) => ({
            label: KIND_LABEL[k],
            options: usable
              .filter((r) => r.kind === k)
              .map((r) => ({ value: r.id, label: r.name })),
          }))}
          onChange={(v: string) => {
            setResourceId(v);
            edited();
          }}
        />
      </Form.Item>
      <PoolWarning resource={selected} />
      {selected && selected.currentHourlyPrice === null && (
        <Alert
          type="warning"
          showIcon
          style={{ marginTop: 8 }}
          title="Bu kaynak için saat ücreti girilmemiş"
          description='Talep açılabilir ama ücret girilmeden onaylanamaz. Muhasebe, "Fiyatlar" ekranından saat ücretini girmelidir.'
        />
      )}
      {selected && (
        <div style={{ margin: '8px 0', color: '#595959', fontSize: 13 }}>
          {selected.maxHours !== null && (
            <div>Tek seferlik üst sınır: {formatQuantity(selected.maxHours)} saat.</div>
          )}
          {selected.minGapHours !== null && selected.minGapHours !== undefined && (
            <div>
              Aynı hane için iki rezervasyon arası en az: {gapText(toNumber(selected.minGapHours))}.
            </div>
          )}
          {selected.currentHourlyPrice !== null && (
            <div>Güncel saat ücreti: {formatUnitPrice(selected.currentHourlyPrice)}.</div>
          )}
        </div>
      )}
      <Form.Item
        label="Başlangıç ve süre"
        validateStatus={errors.time ? 'error' : undefined}
        help={errors.time ?? 'Yarım saat adımıyla, en az 1 saat. Saatler Türkiye saatidir.'}
        style={{ marginTop: 12 }}
      >
        <TimePickerFields
          date={date}
          time={time}
          minutes={minutes}
          onChange={(n) => {
            setDate(n.date);
            setTime(n.time);
            setMinutes(n.minutes);
            edited();
          }}
        />
      </Form.Item>
      <Form.Item label="Not">
        <Input.TextArea
          aria-label="Not"
          rows={2}
          maxLength={300}
          showCount
          value={note}
          onChange={(e) => setNote(e.target.value)}
        />
      </Form.Item>
      {overrideError && (
        <Space orientation="vertical" style={{ display: 'flex', marginBottom: 16 }}>
          <OverrideNotice error={overrideError} />
          <Form.Item
            label="Sınırı aşma gerekçesi"
            style={{ marginBottom: 0 }}
            validateStatus={mustWriteReason ? 'error' : undefined}
            help={mustWriteReason}
          >
            <Input.TextArea
              aria-label="Sınırı aşma gerekçesi"
              rows={2}
              maxLength={300}
              showCount
              value={reason}
              onChange={(e) => setReason(e.target.value)}
            />
          </Form.Item>
        </Space>
      )}
      {serverError != null && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title={describeReservationError(serverError)}
        />
      )}
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" htmlType="submit" loading={submit.pending}>
          {overrideError ? 'Gerekçeyle talebi aç' : 'Talebi aç'}
        </Button>
      </Space>
    </Form>
  );
}

function gapText(hours: number): string {
  const { value, unit } = gapToField(hours);
  return unit === 'day' ? `${formatQuantity(value)} gün` : `${formatQuantity(value)} saat`;
}
