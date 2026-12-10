import { useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Card, Space } from 'antd';
import { ApiError } from '../../api/errors';
import { useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import {
  useCreateVetRecord,
  useListVetAnimals,
  useListVetPriceItems,
} from '../../api/generated/endpoints/veteriner/veteriner';
import type { VetRecordResultDto } from '../../api/generated/model';
import { Money } from '../../components/Money';
import { describeError } from '../../lib/errorMessages';
import { invalidateByPrefix } from '../../lib/queryHelpers';
import { turkeyNowWall } from '../../lib/turkeyTime';
import { PartySelect, type PartyChoice } from './PartySelect';
import { newDraft, toCreateRequest, validateDraft, type DraftErrors } from './recordDraft';
import { RecordFormBody } from './RecordFormBody';
import { useRequestSubmit } from './useRequestSubmit';

/** Yeni veteriner işlemi: müşteri, hayvanlar, açıklama + iç not, kalemler, sonraki kontrol. */
export default function NewRecordPage() {
  const client = useQueryClient();
  const [party, setParty] = useState<PartyChoice | null>(null);
  const [draft, setDraft] = useState(newDraft);
  const [errors, setErrors] = useState<DraftErrors>({ lineErrors: {} });
  const [serverError, setServerError] = useState<string | null>(null);
  const [conflict, setConflict] = useState(false);
  const [done, setDone] = useState<VetRecordResultDto | null>(null);
  const create = useCreateVetRecord();
  const submit = useRequestSubmit();
  // Dokunulmamış zaman ilk gönderimde sabitlenir; yeniden denemeler aynı değeri taşır (idempotent özet).
  const pinnedWall = useRef<string | null>(null);
  const items = useListVetPriceItems({});
  const animals = useListVetAnimals(
    {
      ...(party?.kind === 'Household' ? { householdId: party.id } : {}),
      ...(party?.kind === 'Customer' ? { customerId: party.id } : {}),
      status: 'Active',
      pageSize: 100,
    },
    { query: { enabled: party !== null } },
  );

  const onSubmit = async () => {
    setServerError(null);
    setConflict(false);
    setDone(null);
    const wall = draft.wallTouched ? draft.wall : (pinnedWall.current ??= turkeyNowWall());
    const effective = { ...draft, wall };
    const v = validateDraft(effective, { needsParty: true, hasParty: party !== null });
    setErrors(v.errors);
    if (!v.ok || !party) return;
    try {
      const res = await submit.run((requestId) =>
        create.mutateAsync({ data: toCreateRequest(effective, party, v.lineInputs, requestId) }),
      );
      if (!res) return; // başka bir gönderim sürüyor
      await invalidateByPrefix(client, '/api/vet');
      setDone(res.data);
      submit.renew();
      pinnedWall.current = null;
      setDraft(newDraft());
      setParty(null);
    } catch (e) {
      // requestId korunur (hata sonrası yeniden deneme aynı kimlikle gider); çakışmada hook yeniler.
      setServerError(describeError(e));
      setConflict(e instanceof ApiError && e.code === 'client_id_conflict');
    }
  };

  return (
    <Card title="Yeni veteriner işlemi" style={{ maxWidth: 1000 }}>
      <Space orientation="vertical" size="middle" style={{ display: 'flex' }}>
        {done && (
          <Alert
            type="success"
            showIcon
            closable
            title={
              done.alreadyExisted
                ? 'Bu işlem daha önce zaten kaydedilmişti; yeni kayıt oluşturulmadı.'
                : 'İşlem kaydedildi.'
            }
            description={
              <span>
                Toplam: <Money value={done.record.summary.total} /> (hizmet{' '}
                <Money value={done.record.summary.serviceTotal} />, ilaç{' '}
                <Money value={done.record.summary.medicineTotal} />) ·{' '}
                <Link to={`/veteriner/islemler/${done.record.summary.id}`}>İşlem ayrıntısı</Link>
              </span>
            }
          />
        )}
        {serverError && (
          <Alert
            type="error"
            showIcon
            title={serverError}
            description={
              conflict && (
                <Link to="/veteriner/islemler">
                  İşlemlerim listesinde önceki denemenin kaydedilip kaydedilmediğini kontrol edin
                </Link>
              )
            }
          />
        )}
        <div>
          <strong>Müşteri</strong>
          <div style={{ marginTop: 4 }}>
            <PartySelect
              allowCreate
              value={party}
              onChange={(p) => {
                setParty(p);
                setDraft((d) => ({ ...d, animalIds: [] }));
              }}
            />
          </div>
          {errors.party && <div style={{ color: '#cf1322', fontSize: 12 }}>{errors.party}</div>}
        </div>
        <RecordFormBody
          draft={draft}
          setDraft={setDraft}
          errors={errors}
          animals={animals.data?.data.items ?? []}
          priceItems={items.data?.data ?? []}
          loadingItems={items.isPending}
          loadingAnimals={party !== null && animals.isPending}
        />
        <Button type="primary" loading={submit.pending} onClick={() => void onSubmit()}>
          Kaydet
        </Button>
      </Space>
    </Card>
  );
}
