import { useQueryClient } from '@tanstack/react-query';
import { Alert, App, Button, Input, Modal, Space } from 'antd';
import { useState } from 'react';
import {
  useListVetAnimals,
  useListVetPriceItems,
  useUpdateVetRecord,
} from '../../api/generated/endpoints/veteriner/veteriner';
import type { VetRecordDetailDto } from '../../api/generated/model';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { draftFromDetail, toUpdateRequest, validateDraft, type DraftErrors } from './recordDraft';
import { RecordFormBody } from './RecordFormBody';
import { useSingleFlight } from './useSingleFlight';

export function CorrectRecordModal({
  detail,
  open,
  onClose,
}: {
  detail: VetRecordDetailDto;
  open: boolean;
  onClose: () => void;
}) {
  return (
    <Modal
      open={open}
      title="İşlemi düzelt"
      width={920}
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      <CorrectForm detail={detail} onClose={onClose} />
    </Modal>
  );
}

function CorrectForm({ detail, onClose }: { detail: VetRecordDetailDto; onClose: () => void }) {
  const client = useQueryClient();
  const guard = useSingleFlight();
  const { message } = App.useApp();
  const update = useUpdateVetRecord();
  const [draft, setDraft] = useState(() => draftFromDetail(detail));
  const [reason, setReason] = useState('');
  const [reasonError, setReasonError] = useState<string | null>(null);
  const [errors, setErrors] = useState<DraftErrors>({ lineErrors: {} });
  const [serverError, setServerError] = useState<string | null>(null);
  const party = detail.summary.customer;
  const items = useListVetPriceItems({});
  const animals = useListVetAnimals({
    ...(party.householdId ? { householdId: party.householdId } : {}),
    ...(party.customerId ? { customerId: party.customerId } : {}),
    status: 'Active',
    pageSize: 100,
  });
  const animalOptions = [
    ...detail.animals.map((a) => ({ id: a.id, earTag: a.earTag, name: null as string | null })),
    ...(animals.data?.data.items ?? []).filter((a) => !detail.animals.some((x) => x.id === a.id)),
  ];

  const onSubmit = async () => {
    if (update.isPending) return;
    setServerError(null);
    const v = validateDraft(draft, { needsParty: false, hasParty: true });
    setErrors(v.errors);
    const r = reason.trim();
    const rErr =
      r === ''
        ? 'Düzeltme gerekçesi zorunludur.'
        : r.length < 3
          ? 'Gerekçe en az 3 karakter olmalı.'
          : null;
    setReasonError(rErr);
    if (!v.ok || rErr) return;
    try {
      await update.mutateAsync({
        id: detail.summary.id,
        data: toUpdateRequest(draft, v.lineInputs, r),
      });
      await invalidateByPrefix(client, '/api/vet');
      void message.success('İşlem düzeltildi.');
      onClose();
    } catch (e) {
      setServerError(describeError(e));
    }
  };

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Alert
        type="info"
        showIcon
        title={
          <span>
            Müşteri değiştirilemez; yanlış müşteri için işlemi iptal edip yenisini girin. Yeni
            toplam, bu işleme dağıtılmış ödemenin (<Money value={detail.summary.paidAmount} />)
            altına inemez. Eski içerik düzeltme geçmişinde saklanır.
          </span>
        }
      />
      {serverError && <Alert type="error" showIcon title={serverError} />}
      <RecordFormBody
        draft={draft}
        setDraft={setDraft}
        errors={errors}
        animals={animalOptions}
        priceItems={items.data?.data ?? []}
        loadingItems={items.isPending}
      />
      <div>
        <label style={{ fontWeight: 500 }}>Düzeltme gerekçesi</label>
        <Input.TextArea
          rows={2}
          maxLength={300}
          showCount
          aria-label="Düzeltme gerekçesi"
          status={reasonError ? 'error' : undefined}
          value={reason}
          onChange={(e) => setReason(e.target.value)}
        />
        {reasonError && <div style={{ color: '#cf1322', fontSize: 12 }}>{reasonError}</div>}
      </div>
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" loading={update.isPending} onClick={() => void guard(onSubmit)}>
          Düzeltmeyi kaydet
        </Button>
      </Space>
    </Space>
  );
}
