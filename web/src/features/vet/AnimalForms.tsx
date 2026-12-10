import { useQueryClient } from '@tanstack/react-query';
import { Alert, App, Button, DatePicker, Form, Input, Modal, Select, Space } from 'antd';
import dayjs from 'dayjs';
import { useState } from 'react';
import { ApiError } from '../../api/errors';
import {
  useChangeVetAnimalOwner,
  useCreateVetAnimal,
  useSetVetAnimalStatus,
  useUpdateVetAnimal,
} from '../../api/generated/endpoints/veteriner/veteriner';
import type { AnimalDto, AnimalSex, AnimalSpecies, AnimalStatus } from '../../api/generated/model';
import { describeError } from '../../lib/errorMessages';
import { applyFieldErrors } from '../../lib/formErrors';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { turkeyToday } from '../../lib/turkeyTime';
import { ANIMAL_STATUSES, SEXES, SPECIES } from './labels';
import { PartySelect, type PartyChoice } from './PartySelect';
import { useSingleFlight } from './useSingleFlight';
import { earTagError, normalizeEarTag } from './vetMath';

const OWNER_REQUIRED = 'Sahip (hane ya da üye dışı müşteri) seçin.';

interface AnimalValues {
  earTag: string;
  species: AnimalSpecies;
  sex: AnimalSex;
  breed?: string;
  birthDate: string | null;
  name?: string;
  notes?: string;
}

/** Hayvan kaydı/düzenleme. Düzenlemede sahip değişmez (ayrı işlem). Notlar yalnızca bu veterinere özeldir. */
export function AnimalFormModal({
  open,
  animal,
  onClose,
  onSaved,
}: {
  open: boolean;
  animal: AnimalDto | null;
  onClose: () => void;
  onSaved?: (a: AnimalDto) => void;
}) {
  return (
    <Modal
      open={open}
      title={animal ? 'Hayvanı düzenle' : 'Yeni hayvan'}
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      <AnimalForm animal={animal} onClose={onClose} onSaved={onSaved} />
    </Modal>
  );
}

function AnimalForm({
  animal,
  onClose,
  onSaved,
}: {
  animal: AnimalDto | null;
  onClose: () => void;
  onSaved?: (a: AnimalDto) => void;
}) {
  const [form] = Form.useForm<AnimalValues>();
  const client = useQueryClient();
  const guard = useSingleFlight();
  const { message } = App.useApp();
  const create = useCreateVetAnimal();
  const update = useUpdateVetAnimal();
  const [owner, setOwner] = useState<PartyChoice | null>(null);
  const [ownerError, setOwnerError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const pending = create.isPending || update.isPending;

  const finish = async (v: AnimalValues) => {
    if (pending) return;
    setError(null);
    setOwnerError(null);
    if (!animal && !owner) {
      setOwnerError(OWNER_REQUIRED);
      return;
    }
    const body = {
      earTag: normalizeEarTag(v.earTag),
      species: v.species,
      sex: v.sex,
      breed: v.breed?.trim() || null,
      birthDate: v.birthDate,
      name: v.name?.trim() || null,
      notes: v.notes?.trim() || null,
    };
    try {
      const res = animal
        ? await update.mutateAsync({ id: animal.id, data: body })
        : await create.mutateAsync({
            data: {
              ...body,
              ownerHouseholdId: owner?.kind === 'Household' ? owner.id : null,
              ownerCustomerId: owner?.kind === 'Customer' ? owner.id : null,
            },
          });
      await invalidateByPrefix(client, '/api/vet');
      void message.success(animal ? 'Hayvan güncellendi.' : 'Hayvan kaydedildi.');
      onSaved?.(res.data);
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.status === 400) applyFieldErrors(form, e);
      setError(describeError(e));
    }
  };

  return (
    <>
      {error && <Alert type="error" showIcon title={error} style={{ marginBottom: 16 }} />}
      <Form<AnimalValues>
        form={form}
        layout="vertical"
        requiredMark={false}
        onFinish={(v) => void guard(() => finish(v))}
        onFinishFailed={() => {
          if (!animal && !owner) setOwnerError(OWNER_REQUIRED);
        }}
        initialValues={{
          earTag: animal?.earTag ?? '',
          species: animal?.species ?? 'Cattle',
          sex: animal?.sex ?? 'Female',
          breed: animal?.breed ?? '',
          birthDate: animal?.birthDate ?? null,
          name: animal?.name ?? '',
          notes: animal?.notes ?? '',
        }}
      >
        <Form.Item
          label="Küpe numarası"
          name="earTag"
          extra="Boşluklar yok sayılır, büyük harfe çevrilir. Her hayvan için tekildir."
          rules={[
            {
              validator: (_, v: string | undefined) => {
                const err = earTagError(v ?? '');
                return err ? Promise.reject(new Error(err)) : Promise.resolve();
              },
            },
          ]}
        >
          <Input maxLength={30} />
        </Form.Item>
        <Space wrap>
          <Form.Item label="Tür" name="species">
            <Select style={{ width: 140 }} options={SPECIES} />
          </Form.Item>
          <Form.Item label="Cinsiyet" name="sex">
            <Select style={{ width: 140 }} options={SEXES} />
          </Form.Item>
        </Space>
        <Form.Item label="Irk" name="breed">
          <Input maxLength={60} />
        </Form.Item>
        <Form.Item
          label="Doğum tarihi"
          name="birthDate"
          getValueProps={(v: string | null) => ({ value: v ? dayjs(v) : null })}
          getValueFromEvent={(d: dayjs.Dayjs | null) => (d ? d.format('YYYY-MM-DD') : null)}
        >
          <DatePicker
            format="DD.MM.YYYY"
            disabledDate={(d) => d.format('YYYY-MM-DD') > turkeyToday()}
          />
        </Form.Item>
        <Form.Item label="Adı" name="name">
          <Input maxLength={60} />
        </Form.Item>
        <Form.Item
          label="Notlarım"
          name="notes"
          extra="Yalnızca siz görürsünüz; çiftçi ve diğer veterinerler göremez."
        >
          <Input.TextArea rows={2} maxLength={500} showCount />
        </Form.Item>
        {!animal && (
          <Form.Item
            label="Sahip"
            validateStatus={ownerError ? 'error' : undefined}
            help={ownerError ?? undefined}
          >
            <PartySelect allowCreate value={owner} onChange={setOwner} />
          </Form.Item>
        )}
        <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <Button onClick={onClose}>Vazgeç</Button>
          <Button type="primary" htmlType="submit" loading={pending}>
            Kaydet
          </Button>
        </Space>
      </Form>
    </>
  );
}

/** Durum değişikliği: satıldı/öldü/kesildi için tarih zorunlu, aktif için boş. */
export function AnimalStatusModal({
  animal,
  onClose,
}: {
  animal: AnimalDto | null;
  onClose: () => void;
}) {
  return (
    <Modal
      open={animal !== null}
      title="Durum değiştir"
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      {animal && <StatusForm animal={animal} onClose={onClose} />}
    </Modal>
  );
}

function StatusForm({ animal, onClose }: { animal: AnimalDto; onClose: () => void }) {
  const client = useQueryClient();
  const guard = useSingleFlight();
  const { message } = App.useApp();
  const setStatus = useSetVetAnimalStatus();
  const [status, setStatusValue] = useState<AnimalStatus>(animal.status);
  const [date, setDate] = useState<string | null>(animal.statusDate);
  const [error, setError] = useState<string | null>(null);

  const finish = async () => {
    if (setStatus.isPending) return;
    if (status !== 'Active' && !date) {
      setError('Satıldı, öldü ya da kesildi için tarih zorunludur.');
      return;
    }
    setError(null);
    try {
      await setStatus.mutateAsync({
        id: animal.id,
        data: { status, statusDate: status === 'Active' ? null : date },
      });
      await invalidateByPrefix(client, '/api/vet');
      void message.success('Durum güncellendi.');
      onClose();
    } catch (e) {
      setError(describeError(e));
    }
  };

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      {error && <Alert type="error" showIcon title={error} />}
      <Select
        style={{ width: 200 }}
        aria-label="Durum"
        options={ANIMAL_STATUSES}
        value={status}
        onChange={(s: AnimalStatus) => {
          setStatusValue(s);
          if (s === 'Active') setDate(null);
          else if (!date) setDate(turkeyToday());
        }}
      />
      {status !== 'Active' && (
        <DatePicker
          format="DD.MM.YYYY"
          allowClear={false}
          aria-label="Durum tarihi"
          value={date ? dayjs(date) : null}
          disabledDate={(d) => d.format('YYYY-MM-DD') > turkeyToday()}
          onChange={(d) => setDate(d ? d.format('YYYY-MM-DD') : null)}
        />
      )}
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" loading={setStatus.isPending} onClick={() => void guard(finish)}>
          Kaydet
        </Button>
      </Space>
    </Space>
  );
}

/** Sahip değiştirme: yeni sahip hane ya da kendi üye dışı müşteriniz; sahiplik geçmişi korunur. */
export function AnimalOwnerModal({
  animal,
  onClose,
}: {
  animal: AnimalDto | null;
  onClose: () => void;
}) {
  return (
    <Modal
      open={animal !== null}
      title="Sahip değiştir"
      footer={null}
      onCancel={onClose}
      destroyOnHidden
    >
      {animal && <OwnerForm animal={animal} onClose={onClose} />}
    </Modal>
  );
}

function OwnerForm({ animal, onClose }: { animal: AnimalDto; onClose: () => void }) {
  const client = useQueryClient();
  const guard = useSingleFlight();
  const { message } = App.useApp();
  const change = useChangeVetAnimalOwner();
  const [owner, setOwner] = useState<PartyChoice | null>(null);
  const [note, setNote] = useState('');
  const [error, setError] = useState<string | null>(null);

  const finish = async () => {
    if (change.isPending) return;
    if (!owner) {
      setError('Yeni sahibi seçin.');
      return;
    }
    setError(null);
    try {
      await change.mutateAsync({
        id: animal.id,
        data: {
          ownerHouseholdId: owner.kind === 'Household' ? owner.id : null,
          ownerCustomerId: owner.kind === 'Customer' ? owner.id : null,
          note: note.trim() === '' ? null : note.trim(),
        },
      });
      await invalidateByPrefix(client, '/api/vet');
      void message.success('Sahip değiştirildi.');
      onClose();
    } catch (e) {
      setError(describeError(e));
    }
  };

  return (
    <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
      <Alert
        type="info"
        showIcon
        title="Yeni sahip hane, hayvanın önceki tedavi geçmişini (tarih, açıklama, ilaç) görür; tutar ve ödeme bilgisi görünmez. Sahiplik geçmişi saklanır."
      />
      {error && <Alert type="error" showIcon title={error} />}
      <PartySelect allowCreate value={owner} onChange={setOwner} />
      <Input.TextArea
        rows={2}
        maxLength={300}
        placeholder="Not (isteğe bağlı)"
        aria-label="Sahiplik notu"
        value={note}
        onChange={(e) => setNote(e.target.value)}
      />
      <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
        <Button onClick={onClose}>Vazgeç</Button>
        <Button type="primary" loading={change.isPending} onClick={() => void guard(finish)}>
          Sahibi değiştir
        </Button>
      </Space>
    </Space>
  );
}
