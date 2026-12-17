import { Alert, App, Button, Descriptions, Form, Input, Modal, Select, Space } from 'antd';
import { useState } from 'react';
import { ApiError } from '../../api/errors';
import {
  useApproveReservation,
  useListMachineOperators,
  useListReservationResources,
} from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import type { ReservationDto } from '../../api/generated/model';
import { keepPreviousData } from '@tanstack/react-query';
import { useSingleFlight } from '../vet/useSingleFlight';
import { useRefreshReservations } from './access';
import {
  OverrideNotice,
  PoolWarning,
  describeReservationError,
  exceededLimitNames,
  isOverridable,
  reasonError,
  violatedLimitNames,
} from './labels';
import { TimePickerFields } from './TimePickerFields';
import { endIso, formatRange, minutesBetween, splitIso, wallToIso } from './time';

/**
 * Onay: talep olduğu gibi ya da saat/kaynak değiştirilerek onaylanır. Makinede operatör zorunludur
 * (meşgul operatör seçilemez). Onay yeni bir sınır ihlali doğurursa hangi sınır olduğu yazılır, gerekçe istenir
 * ve aynı onay gerekçeyle yeniden gönderilir.
 */
export function ApproveModal({
  reservation,
  onClose,
}: {
  reservation: ReservationDto | null;
  onClose: () => void;
}) {
  return (
    <Modal
      open={reservation !== null}
      title="Talebi onayla"
      footer={null}
      width={640}
      onCancel={onClose}
      destroyOnHidden
    >
      {reservation && (
        <ApproveForm key={reservation.id} reservation={reservation} onClose={onClose} />
      )}
    </Modal>
  );
}

function ApproveForm({
  reservation: r,
  onClose,
}: {
  reservation: ReservationDto;
  onClose: () => void;
}) {
  const { message } = App.useApp();
  const refresh = useRefreshReservations();
  const approve = useApproveReservation();
  const guard = useSingleFlight();
  const original = {
    ...splitIso(r.startAt),
    minutes: minutesBetween(r.startAt, r.endAt),
  };
  const [date, setDate] = useState(original.date);
  const [time, setTime] = useState(original.time);
  const [minutes, setMinutes] = useState(original.minutes);
  const [resourceId, setResourceId] = useState(r.resourceId);
  const [operatorId, setOperatorId] = useState<string | undefined>(r.operatorUserId ?? undefined);
  const [note, setNote] = useState('');
  const [reason, setReason] = useState('');
  const [reasonFor, setReasonFor] = useState<string | null>(null);
  const [overrideError, setOverrideError] = useState<ApiError | null>(null);
  const [operatorError, setOperatorError] = useState<string | null>(null);
  const [serverError, setServerError] = useState<unknown>(null);
  const [pending, setPending] = useState(false);
  const machine = r.kind === 'Machine';

  const resources = useListReservationResources({ kind: r.kind });
  const sameKind = (resources.data?.data ?? []).filter((x) => x.isActive);
  const selected = sameKind.find((x) => x.id === resourceId);

  const startAt = wallToIso(date, time);
  const endAt = endIso(date, time, minutes);
  const operators = useListMachineOperators(
    { startAt, endAt, exceptReservationId: r.id },
    { query: { enabled: machine, placeholderData: keepPreviousData } },
  );
  // Saat değişince seçili operatör meşgul çıkabilir; seçim görünür biçimde uyarılır ve gönderilmez.
  const operatorBusy =
    !operators.isPlaceholderData &&
    (operators.data?.data ?? []).some((o) => o.userId === operatorId && o.isBusy);

  const changedTime =
    startAt !== new Date(r.startAt).toISOString() || endAt !== new Date(r.endAt).toISOString();
  const changedResource = resourceId !== r.resourceId;
  const unchanged = !changedTime && !changedResource;

  const submit = async () => {
    setServerError(null);
    if (machine && !operatorId) {
      setOperatorError('Makine talebini onaylamak için operatör seçin.');
      return;
    }
    if (machine && operatorBusy) return; // uyarı alanda zaten yazıyor
    setOperatorError(null);
    if (overrideError && reasonError(reason)) return;
    setPending(true);
    try {
      await approve.mutateAsync({
        id: r.id,
        data: {
          startAt: changedTime ? startAt : null,
          endAt: changedTime ? endAt : null,
          resourceId: changedResource ? resourceId : null,
          operatorUserId: machine ? (operatorId ?? null) : null,
          overrideReason: overrideError ? reason.trim() : null,
          note: note.trim() === '' ? null : note.trim(),
        },
      });
      void message.success(unchanged ? 'Talep onaylandı.' : 'Talep değiştirilerek onaylandı.');
      await refresh();
      onClose();
    } catch (e) {
      if (isOverridable(e)) {
        // Önceki gerekçe başka bir sınır için yazılmışsa yeni ihlale taşınmaz.
        const limits = violatedLimitNames(e).join('|');
        if (reasonFor !== null && reasonFor !== limits) setReason('');
        setReasonFor(limits);
        setOverrideError(e);
      } else {
        setServerError(e);
      }
    } finally {
      setPending(false);
    }
  };

  const exceeded = exceededLimitNames(r);
  const mustWriteReason = overrideError !== null ? reasonError(reason) : undefined;

  return (
    <Form layout="vertical" requiredMark={false} onFinish={() => void guard(submit)}>
      <Descriptions size="small" column={1} bordered style={{ marginBottom: 16 }}>
        <Descriptions.Item label="Hane">{`${r.memberNo} · ${r.householdName}`}</Descriptions.Item>
        <Descriptions.Item label="İstenen">
          {`${r.requestedResourceName ?? r.resourceName} · ${formatRange(r.requestedStartAt, r.requestedEndAt)}`}
        </Descriptions.Item>
        {r.note && <Descriptions.Item label="Talep notu">{r.note}</Descriptions.Item>}
        {r.exceededLimit && (
          <Descriptions.Item label="Sınır aşıldı">
            {exceeded.join(', ') || 'Evet'}
            {r.exceedReason ? ` · Gerekçe: ${r.exceedReason}` : ''}
            {r.exceededByName ? ` (${r.exceededByName})` : ''}
          </Descriptions.Item>
        )}
      </Descriptions>
      <Form.Item label="Kuyu / makine">
        <Select
          aria-label="Kuyu / makine"
          style={{ width: '100%' }}
          value={resourceId}
          options={sameKind.map((x) => ({ value: x.id, label: x.name }))}
          onChange={(v: string) => {
            setResourceId(v);
            setOverrideError(null);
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
          description='Ücret girilmeden talep onaylanamaz. Muhasebe, "Fiyatlar" ekranından saat ücretini girmelidir.'
        />
      )}
      <Form.Item label="Saat (isterseniz değiştirin)" style={{ marginTop: 12 }}>
        <TimePickerFields
          date={date}
          time={time}
          minutes={minutes}
          allowPast
          onChange={(n) => {
            setDate(n.date);
            setTime(n.time);
            setMinutes(n.minutes);
            setOverrideError(null);
          }}
        />
      </Form.Item>
      {machine && (
        <Form.Item
          label="Operatör"
          validateStatus={operatorError || operatorBusy ? 'error' : undefined}
          help={
            operatorBusy
              ? 'Seçili operatörün bu saatte başka işi var. Başka operatör ya da saat seçin.'
              : (operatorError ?? 'Zorunlu. O saatte başka işi olan operatör seçilemez.')
          }
        >
          <Select
            aria-label="Operatör"
            style={{ width: '100%' }}
            loading={operators.isPending}
            placeholder="Operatör seçin"
            value={operatorId}
            options={(operators.data?.data ?? []).map((o) => ({
              value: o.userId,
              disabled: o.isBusy,
              label: o.isBusy ? `${o.fullName} (meşgul)` : o.fullName,
            }))}
            onChange={(v: string) => {
              setOperatorId(v);
              setOperatorError(null);
            }}
          />
        </Form.Item>
      )}
      <Form.Item label="Karar notu (isteğe bağlı)">
        <Input.TextArea
          aria-label="Karar notu"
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
        <Button type="primary" htmlType="submit" loading={pending}>
          {overrideError
            ? 'Gerekçeyle onayla'
            : unchanged
              ? 'Olduğu gibi onayla'
              : 'Değiştirerek onayla'}
        </Button>
      </Space>
    </Form>
  );
}
