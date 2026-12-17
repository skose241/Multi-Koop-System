import { Alert, App, Button, Descriptions, Form, Input, Modal, Space } from 'antd';
import { useState } from 'react';
import {
  useCompleteReservation,
  useCorrectReservationUsage,
  useListReservationResources,
} from '../../api/generated/endpoints/rezervasyon/rezervasyon';
import type { ReservationDto } from '../../api/generated/model';
import { formatMoney, formatQuantity, formatUnitPrice } from '../../lib/format';
import { useSingleFlight } from '../vet/useSingleFlight';
import { useRefreshReservations } from './access';
import { describeReservationError } from './labels';
import { TimePickerFields } from './TimePickerFields';
import {
  endIso,
  formatMinutes,
  formatRange,
  hoursToMinutes,
  minutesBetween,
  minutesToHoursValue,
  splitIso,
  wallToIso,
} from './time';

export type UsageMode = 'complete' | 'correct';

/** Gerçek kullanım (başlangıç + süre) girişi ya da düzeltmesi. Tutarı sunucu hesaplar; ekranda yalnızca sunucunun değerleri gösterilir. */
export function UsageModal({
  reservation,
  mode,
  onClose,
}: {
  reservation: ReservationDto | null;
  mode: UsageMode;
  onClose: () => void;
}) {
  return (
    <Modal
      open={reservation !== null}
      title={mode === 'complete' ? 'Kullanım saatini gir' : 'Kullanımı düzelt'}
      footer={null}
      width={620}
      onCancel={onClose}
      destroyOnHidden
    >
      {reservation && (
        <UsageForm key={reservation.id} reservation={reservation} mode={mode} onClose={onClose} />
      )}
    </Modal>
  );
}

function UsageForm({
  reservation: r,
  mode,
  onClose,
}: {
  reservation: ReservationDto;
  mode: UsageMode;
  onClose: () => void;
}) {
  const { modal } = App.useApp();
  const refresh = useRefreshReservations();
  const complete = useCompleteReservation();
  const correct = useCorrectReservationUsage();
  const guard = useSingleFlight();
  const resources = useListReservationResources({ kind: r.kind });
  const resource = (resources.data?.data ?? []).find((x) => x.id === r.resourceId);

  // Öneri: rezervasyon saatleri (düzeltmede mevcut gerçek kullanım).
  const suggestedStart = mode === 'correct' && r.actualStartAt ? r.actualStartAt : r.startAt;
  const suggestedMinutes =
    mode === 'correct' && r.actualHours !== null
      ? hoursToMinutes(r.actualHours)
      : minutesBetween(r.startAt, r.endAt);
  const init = splitIso(suggestedStart);
  const [date, setDate] = useState(init.date);
  const [time, setTime] = useState(init.time);
  const [minutes, setMinutes] = useState(suggestedMinutes);
  const [reason, setReason] = useState('');
  const [reasonError, setReasonError] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [pending, setPending] = useState(false);

  const submit = async () => {
    setError(null);
    if (mode === 'correct') {
      const trimmed = reason.trim();
      if (trimmed.length < 3) {
        setReasonError('Düzeltme gerekçesi en az 3 karakter olmalı.');
        return;
      }
    }
    setReasonError(null);
    setPending(true);
    try {
      const actualStartAt = wallToIso(date, time);
      const actualHours = minutesToHoursValue(minutes);
      const result =
        mode === 'complete'
          ? await complete.mutateAsync({ id: r.id, data: { actualStartAt, actualHours } })
          : await correct.mutateAsync({
              id: r.id,
              data: { actualStartAt, actualHours, reason: reason.trim() },
            });
      await refresh();
      const saved = result.data;
      onClose();
      modal.success({
        title: mode === 'complete' ? 'Kullanım kaydedildi' : 'Kullanım düzeltildi',
        content: (
          <Space orientation="vertical">
            <span>
              {`Kullanım: ${formatQuantity(saved.actualHours)} saat × ${formatUnitPrice(saved.unitPrice)}`}
            </span>
            <strong>{`Hesaba yazılan tutar (sunucu): ${formatMoney(saved.chargeAmount)}`}</strong>
            {saved.lateEntered && (
              <Alert
                type="info"
                showIcon
                title="Kullanım günü kapanmış bir döneme düştüğü için borç şimdiki açık döneme yazıldı."
              />
            )}
          </Space>
        ),
      });
    } catch (e) {
      setError(e);
    } finally {
      setPending(false);
    }
  };

  return (
    <Form layout="vertical" requiredMark={false} onFinish={() => void guard(submit)}>
      <Descriptions size="small" column={1} bordered style={{ marginBottom: 16 }}>
        <Descriptions.Item label="Hane">{`${r.memberNo} · ${r.householdName}`}</Descriptions.Item>
        <Descriptions.Item label="Kaynak">{r.resourceName}</Descriptions.Item>
        <Descriptions.Item label="Rezervasyon">{formatRange(r.startAt, r.endAt)}</Descriptions.Item>
        {mode === 'correct' && (
          <Descriptions.Item label="Şimdiki kayıt">
            {`${formatQuantity(r.actualHours)} saat · ${formatMoney(r.chargeAmount)}`}
          </Descriptions.Item>
        )}
        <Descriptions.Item label="Güncel saat ücreti">
          {resource?.currentHourlyPrice !== null && resource?.currentHourlyPrice !== undefined
            ? formatUnitPrice(resource.currentHourlyPrice)
            : 'Girilmemiş'}
        </Descriptions.Item>
      </Descriptions>
      {resource && resource.currentHourlyPrice === null && (
        <Alert
          type="warning"
          showIcon
          style={{ marginBottom: 16 }}
          title="Bu kaynak için saat ücreti girilmemiş"
          description="Kayıt reddedilebilir. Muhasebe, Fiyatlar ekranından saat ücretini girmelidir."
        />
      )}
      <Form.Item
        label="Gerçek kullanım: başlangıç ve süre"
        help="Öneri olarak rezervasyon saatleri dolduruldu; gerçek saati girin. Saatler Türkiye saatidir."
      >
        <TimePickerFields
          date={date}
          time={time}
          minutes={minutes}
          allowPast
          labelPrefix="Kullanım "
          durationMin={30}
          onChange={(n) => {
            setDate(n.date);
            setTime(n.time);
            setMinutes(n.minutes);
          }}
        />
      </Form.Item>
      <Alert
        type="info"
        showIcon
        style={{ marginBottom: 16 }}
        title={`Kullanım: ${formatRange(wallToIso(date, time), endIso(date, time, minutes))} (${formatMinutes(minutes)})`}
        description="Tutar kullanım gününün saat ücretiyle sunucuda hesaplanır; kaydedince gösterilir. Kullanım günü kapanmış bir döneme düşüyorsa borç şimdiki açık döneme 'geç girilen kullanım' olarak yazılır."
      />
      {mode === 'correct' && (
        <Form.Item
          label="Düzeltme gerekçesi"
          validateStatus={reasonError ? 'error' : undefined}
          help={
            reasonError ?? 'Eski kayıt ters kayıtla düzeltilir; eski değer ve gerekçe saklanır.'
          }
        >
          <Input.TextArea
            aria-label="Düzeltme gerekçesi"
            rows={2}
            maxLength={300}
            showCount
            value={reason}
            onChange={(e) => setReason(e.target.value)}
          />
        </Form.Item>
      )}
      {error != null && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title={describeReservationError(error)}
        />
      )}
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" htmlType="submit" loading={pending}>
          {mode === 'complete' ? 'Kullanımı kaydet' : 'Düzeltmeyi kaydet'}
        </Button>
      </Space>
    </Form>
  );
}
